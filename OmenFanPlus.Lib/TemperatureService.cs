using System;
using System.Collections.Generic;
using System.Globalization;
using LibreHardwareMonitor.Hardware;
using PawnIoInfo = LibreHardwareMonitor.PawnIo.PawnIo;

namespace OmenFanPlus.Lib
{
    public enum CpuTemperatureSource
    {
        None,
        /// <summary>The processor's own sensor, read through the signed PawnIO driver.</summary>
        CpuSensor,
        /// <summary>The ACPI thermal zone, which needs no driver.</summary>
        AcpiThermalZone,
    }

    /// <summary>Temperatures in °C; null when no source could provide one.</summary>
    public readonly record struct TemperatureReading(float? Cpu, float? Gpu, CpuTemperatureSource CpuSource);

    /// <summary>
    /// One temperature sensor of a processor as the sensor library left it after an update: its name, its value
    /// (null when it has none) and whether it is a single core's own sensor.
    /// </summary>
    internal readonly record struct CpuSensorValue(string Name, float? Value, bool PerCore);

    /// <summary>
    /// CPU and GPU temperatures through LibreHardwareMonitorLib, without the WinRing0 driver.
    /// CPU: the processor's own sensor when PawnIO is installed, otherwise the ACPI thermal zone.
    /// GPU: NVIDIA's NVAPI (or AMD's ADL), which run in user mode.
    /// </summary>
    public static class TemperatureService
    {
        /// <summary>How old the GPU reading may be while the popup is open.</summary>
        public static readonly TimeSpan GpuIntervalVisible = TimeSpan.FromSeconds(2);

        /// <summary>
        /// How old the GPU reading may be for background work (the custom fan curve): every NVAPI query can keep a
        /// hybrid-graphics dGPU awake, so it isn't asked every couple of seconds around the clock.
        /// </summary>
        public static readonly TimeSpan GpuIntervalBackground = TimeSpan.FromSeconds(15);

        /// <summary>
        /// How old the GPU reading may be when nothing but the tray icon's tooltip shows it. The library can only
        /// refresh a GPU as a whole (clocks, fans, memory, power, PCIe throughput: about 65 ms and 10 ms of CPU
        /// time on an RTX 2060), which at the background interval was close to half of everything the app did
        /// while idle, for a number nobody sees until the pointer is on the icon. Auto mode, the custom curve and
        /// the popup ask at their own, shorter intervals, and the tray asks again when the pointer reaches the icon.
        /// </summary>
        public static readonly TimeSpan GpuIntervalTooltip = TimeSpan.FromSeconds(60);

        // CPU temperature sensors in order of preference. Intel: "CPU Package", "Core Max".
        // AMD Ryzen (LibreHardwareMonitor's Amd17Cpu): "Core (Tctl/Tdie)", "Core (Tdie)", "CCDs Max (Tdie)", "Core (Tctl)".
        private const string CoreMaxName = "Core Max";
        private static readonly string[] CpuSensorNames =
            { PackageTemperature.SensorName, CoreMaxName, "Core (Tctl/Tdie)", "Core (Tdie)", "CCDs Max (Tdie)", "Core (Tctl)", "CPU Cores" };

        private static readonly object Lock = new();
        private static Computer _computer;
        private static DateTime _lastGpuUpdate = DateTime.MinValue;
        private static float? _lastGpu;

        // The package temperature read on its own (see PackageTemperature). Readings a millisecond apart were
        // measured up to 4 °C apart under bursty load, so it has to agree within 5 °C three times, in at most
        // ten tries, before the library's whole-processor update is left out.
        private static PackageTemperature _package;
        private static AgreementGate _packageGate = NewPackageGate();
        private static bool _packageRuledOut;

        private static AgreementGate NewPackageGate() =>
            new AgreementGate(agreementsNeeded: 3, maxComparisons: 10, tolerance: 5f, maxFailures: 3, maxRelapses: 2);

        /// <summary>
        /// Says, for the log, when the way a temperature is read changes. Raised rarely, on the thread that is
        /// reading and inside the service's lock, so a handler must not call back into the service.
        /// </summary>
        public static event Action<string> Message;

        /// <summary>Whether PawnIO was installed when the app started (LibreHardwareMonitor checks once).</summary>
        public static bool PawnIoInstalled => PawnIoInfo.IsInstalled;

        public static Version PawnIoVersion => PawnIoInfo.Version;

        /// <summary>Opens the CPU and GPU sensors only: no motherboard, embedded-controller or SMBus access.</summary>
        public static void Open()
        {
            lock (Lock)
            {
                if (_computer != null)
                    return;

                var computer = new Computer { IsCpuEnabled = true, IsGpuEnabled = true };
                computer.Open();
                _computer = computer;
            }
        }

        public static void Close()
        {
            lock (Lock)
            {
                _package?.Dispose();
                _package = null;
                _packageGate = NewPackageGate();
                _packageRuledOut = false;
                AcpiThermalZone.Close();

                _computer?.Close();
                _computer = null;
            }
        }

        public static TemperatureReading Read() => Read(GpuIntervalVisible);

        /// <param name="gpuMaxAge">Query the GPU only if the last GPU reading is older than this.</param>
        public static TemperatureReading Read(TimeSpan gpuMaxAge)
        {
            lock (Lock)
            {
                float? cpu = null;
                var updateGpu = DateTime.UtcNow - _lastGpuUpdate >= gpuMaxAge;

                if (_computer != null)
                {
                    float? gpu = null;
                    var all = _computer.Hardware;
                    var processors = 0;
                    foreach (var hardware in all)
                    {
                        if (hardware.HardwareType == HardwareType.Cpu)
                            processors++;
                    }

                    foreach (var hardware in all)
                    {
                        try
                        {
                            switch (hardware.HardwareType)
                            {
                                case HardwareType.Cpu:
                                    cpu ??= ReadCpu(hardware, onlyProcessor: processors == 1);
                                    break;
                                case HardwareType.GpuNvidia:
                                case HardwareType.GpuAmd:
                                    if (!updateGpu)
                                        break;
                                    hardware.Update();
                                    var core = FindTemperature(hardware, "GPU Core");
                                    if (core != null && (gpu == null || core > gpu))
                                        gpu = core;
                                    break;
                            }
                        }
                        catch (Exception)
                        {
                            // One failing sensor library (e.g. a driver that disappeared) must not take the
                            // others down; the caller falls back for whatever stays null.
                        }
                    }

                    // Without PawnIO the CPU sensors exist but have no value, so cpu stays null.
                    if (updateGpu)
                    {
                        _lastGpu = gpu;
                        _lastGpuUpdate = DateTime.UtcNow;
                    }
                }

                if (cpu != null)
                    return new TemperatureReading(cpu, _lastGpu, CpuTemperatureSource.CpuSensor);

                var acpi = AcpiThermalZone.ReadHottestZone();
                return new TemperatureReading(acpi, _lastGpu,
                    acpi != null ? CpuTemperatureSource.AcpiThermalZone : CpuTemperatureSource.None);
            }
        }

        public static string Describe(CpuTemperatureSource source) => source switch
        {
            CpuTemperatureSource.CpuSensor => "CPU temperature from the processor's own sensor (via PawnIO).",
            CpuTemperatureSource.AcpiThermalZone when PawnIoInstalled =>
                "CPU temperature from the ACPI thermal zone: PawnIO is installed, but the processor sensor didn't answer.",
            CpuTemperatureSource.AcpiThermalZone =>
                "CPU temperature from the ACPI thermal zone, which follows the CPU closely. " +
                "Install PawnIO to read the processor's own sensor.",
            _ => "No CPU temperature source is available.",
        };

        internal static void Say(string message)
        {
            try
            {
                Message?.Invoke(message);
            }
            catch (Exception)
            {
                // A log line that can't be written must not cost a reading.
            }
        }

        // One processor's temperature. The caller holds Lock.
        private static float? ReadCpu(IHardware processor, bool onlyProcessor)
        {
            if (_package != null && _packageGate.State == GateState.Trusted)
            {
                var direct = _package.Read();
                var state = _packageGate.Report(direct != null);
                if (direct != null)
                    return direct;

                // Not valid or not readable this time: update the processor through the library and take what
                // that update produced (see PickCpuTemperature for what it may have left from earlier).
                if (state == GateState.Checking)
                    Say("CPU temperature: the direct package read stopped answering; comparing it with the sensor library again");
                else if (state == GateState.Rejected)
                    GiveUpOnPackage("CPU temperature: the direct package read keeps failing; staying with the sensor library");
            }

            // While the direct read is on trial it is taken just before the library's update, which reads the
            // same register about a millisecond in (and then spends ~80 ms on the rest).
            float? trial = null;
            var onTrial = _package != null && _packageGate.State == GateState.Checking;
            if (onTrial)
                trial = _package.Read();

            processor.Update();
            var value = FindCpuTemperature(processor);

            if (onTrial)
                ComparePackage(trial);
            else if (_package == null && !_packageRuledOut)
                TryOpenPackage(processor, onlyProcessor);

            return value;
        }

        private static void ComparePackage(float? trial)
        {
            // Without a package reading from the library there is nothing to hold the trial against this time.
            if (_package.LibraryValue is not float library)
                return;

            switch (_packageGate.Compare(trial, library))
            {
                case GateState.Trusted:
                    Say("CPU temperature: reading the package sensor directly from now on " +
                        $"(it agrees with the sensor library, {Format(library)} °C)");
                    break;
                case GateState.Rejected:
                    GiveUpOnPackage("CPU temperature: staying with the sensor library; the direct package read gave " +
                                    $"{Format(trial)} against its {Format(library)} °C");
                    break;
            }
        }

        private static void TryOpenPackage(IHardware processor, bool onlyProcessor)
        {
            // Reading the register without pinning the thread is only right with a single package, which is
            // every laptop; and it needs PawnIO, like the library's own read.
            if (!onlyProcessor || !PawnIoInstalled)
            {
                _packageRuledOut = true;
                return;
            }

            var sensor = PackageTemperature.FindSensor(processor);
            if (sensor == null)
            {
                _packageRuledOut = true;
                return;
            }

            // No reading from the library yet: nothing to compare with, so look again at the next reading.
            if (sensor.Value == null)
                return;

            _package = PackageTemperature.TryOpen(sensor);
            if (_package == null)
                _packageRuledOut = true;
            else
                _packageGate = NewPackageGate();
        }

        private static void GiveUpOnPackage(string message)
        {
            _package?.Dispose();
            _package = null;
            _packageRuledOut = true;
            Say(message);
        }

        private static string Format(float? value) =>
            value is float v ? v.ToString("0", CultureInfo.InvariantCulture) : "nothing";

        // The processor's temperature from the sensors its last update left.
        internal static float? FindCpuTemperature(IHardware cpu)
        {
            var temperatures = new List<CpuSensorValue>();
            foreach (var sensor in cpu.Sensors)
            {
                if (sensor.SensorType != SensorType.Temperature)
                    continue;

                // A core's own sensor carries TjMax and slope, like the package sensor; the sensors worked out
                // from them ("Core Max", "Core Average", the distances to TjMax) carry none.
                var perCore = sensor.Name != PackageTemperature.SensorName && PackageTemperature.HasTjMaxAndSlope(sensor);
                temperatures.Add(new CpuSensorValue(sensor.Name, sensor.Value, perCore));
            }

            return PickCpuTemperature(temperatures);
        }

        /// <summary>
        /// The first sensor in the order of preference that holds a temperature.
        ///
        /// "Core Max" needs a second look. The library writes it only in an update in which a core answered and
        /// never clears it, so by itself it can be left over from an earlier update: one reading earlier before
        /// 2.4, hours earlier now that the package is normally read without updating the library. A core's own
        /// sensor is cleared whenever that core doesn't answer, so "Core Max" is only believed when one of them
        /// holds a value. With nothing believable the answer is null and the caller turns to the ACPI zone.
        /// </summary>
        internal static float? PickCpuTemperature(IReadOnlyList<CpuSensorValue> temperatures)
        {
            foreach (var name in CpuSensorNames)
            {
                if (name == CoreMaxName && !AnyCoreAnswered(temperatures))
                    continue;

                foreach (var sensor in temperatures)
                {
                    if (sensor.Name == name && IsTemperature(sensor.Value))
                        return sensor.Value;
                }
            }

            return null;
        }

        private static bool AnyCoreAnswered(IReadOnlyList<CpuSensorValue> temperatures)
        {
            foreach (var sensor in temperatures)
            {
                if (sensor.PerCore && sensor.Value != null)
                    return true;
            }

            return false;
        }

        private static bool IsTemperature(float? value) => value is float v && !float.IsNaN(v) && v > 0;

        private static float? FindTemperature(IHardware hardware, string name)
        {
            foreach (var sensor in hardware.Sensors)
            {
                if (sensor.SensorType == SensorType.Temperature && sensor.Name == name && IsTemperature(sensor.Value))
                    return sensor.Value;
            }

            return null;
        }
    }
}
