using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;

namespace OmenFanPlus.Lib
{
    /// <summary>
    /// Reads the ACPI thermal zones through Windows' own performance counters. Needs no driver.
    /// On the OMEN 15-dc1xxx, \_TZ.TZ01 follows the CPU closely (it rose from 67 to 81 °C under load).
    ///
    /// The counters are read with PDH, inside this process: about 0.1 ms of CPU time per reading on that
    /// laptop. Asking WMI for the same counters, which is all that versions before 2.4 did, took about 5 ms
    /// of CPU time here plus 1 to 3 ms in WmiPrvSE.exe, every time. WMI is still what the PDH readings are
    /// checked against before they are relied on, and what is used whenever PDH has nothing to say.
    /// </summary>
    internal static class AcpiThermalZone
    {
        // PDH and WMI show the same counters, so two readings taken together differ only if the zone changed in
        // the ~25 ms between them.
        private const float Tolerance = 2f;

        private static AgreementGate _gate = NewGate();
        private static Counters _counters;

        private static AgreementGate NewGate() =>
            new AgreementGate(agreementsNeeded: 2, maxComparisons: 6, tolerance: Tolerance, maxFailures: 3, maxRelapses: 2);

        /// <summary>The hottest zone in °C, or null if there is none. The caller holds TemperatureService's lock.</summary>
        public static float? ReadHottestZone()
        {
            if (_gate.State == GateState.Trusted)
            {
                var value = ReadCounters();
                switch (_gate.Report(value != null))
                {
                    case GateState.Checking:
                        TemperatureService.Say("ACPI thermal zone: the performance counter stopped answering; comparing it with WMI again");
                        break;
                    case GateState.Rejected:
                        TemperatureService.Say("ACPI thermal zone: the performance counter keeps failing; staying with WMI");
                        CloseCounters();
                        break;
                }

                if (value != null)
                    return value;
            }

            var wmi = ReadHottestZoneWmi();
            // Only a reading WMI has as well can vouch for the counters; without one this is what it always was.
            if (_gate.State == GateState.Checking && wmi is float reference)
                Compare(reference);
            return wmi;
        }

        private static void Compare(float reference)
        {
            var candidate = ReadCounters();
            switch (_gate.Compare(candidate, reference))
            {
                case GateState.Trusted:
                    TemperatureService.Say("ACPI thermal zone: reading the performance counter directly from now on " +
                                           $"(it agrees with WMI, {Format(reference)} °C)");
                    break;
                case GateState.Rejected:
                    TemperatureService.Say("ACPI thermal zone: staying with WMI; the direct counter read gave " +
                                           $"{Format(candidate)} against WMI's {Format(reference)} °C");
                    CloseCounters();
                    break;
            }
        }

        private static string Format(float? value) =>
            value is float v ? v.ToString("0.0", CultureInfo.InvariantCulture) : "nothing";

        private static float? ReadCounters()
        {
            try
            {
                _counters ??= Counters.TryOpen();
                return _counters?.ReadHottest();
            }
            catch (Exception)
            {
                // pdh.dll missing or refusing: the caller falls back to WMI.
                return null;
            }
        }

        private static void CloseCounters()
        {
            _counters?.Dispose();
            _counters = null;
        }

        /// <summary>Releases the PDH query. The caller holds TemperatureService's lock.</summary>
        public static void Close()
        {
            CloseCounters();
            _gate = NewGate();
        }

        /// <summary>The same counters through WMI: slower, and the reference the PDH readings are held against.</summary>
        internal static float? ReadHottestZoneWmi()
        {
            try
            {
                using var searcher = new ManagementObjectSearcher(new ManagementScope(@"root\cimv2"),
                    new ObjectQuery("SELECT HighPrecisionTemperature, Temperature FROM Win32_PerfFormattedData_Counters_ThermalZoneInformation"),
                    new EnumerationOptions { Timeout = TimeSpan.FromSeconds(3) });
                using var results = searcher.Get();

                return Hottest(results.OfType<ManagementBaseObject>().Select(ToCelsius));
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static float? ToCelsius(ManagementBaseObject zone) =>
            FromWmi(zone["HighPrecisionTemperature"], zone["Temperature"]);

        /// <summary>
        /// One zone from the two property values as WMI hands them over: boxed unsigned 32-bit numbers. Anything
        /// else counts as no value, as it always did.
        /// </summary>
        internal static float? FromWmi(object highPrecision, object kelvin) =>
            ToCelsius(highPrecision as uint?, kelvin as uint?);

        /// <summary>
        /// One zone in °C from its two counters: HighPrecisionTemperature is in tenths of a kelvin, Temperature
        /// in whole kelvin and only used when the first has no value.
        /// </summary>
        internal static float? ToCelsius(long? tenthsOfKelvin, long? kelvin)
        {
            if (tenthsOfKelvin is long tenths && tenths > 0)
                return tenths / 10f - 273.15f;
            if (kelvin is long whole && whole > 0)
                return whole - 273.15f;
            return null;
        }

        /// <summary>The hottest of the zones that report a believable temperature (above 0 and below 125 °C).</summary>
        internal static float? Hottest(IEnumerable<float?> zones)
        {
            float? hottest = null;
            foreach (var zone in zones)
            {
                if (zone is float t && t > 0 && t < 125 && (hottest == null || t > hottest))
                    hottest = t;
            }

            return hottest;
        }

        // PDH_FMT_COUNTERVALUE_ITEM_W as PdhGetFormattedCounterArrayW fills it in for a 64-bit value: the instance
        // name (a pointer into the same buffer), then the status and the value, each aligned to 8 bytes.
        internal const int ItemSize = 24;
        internal const int ItemStatusOffset = 8;
        internal const int ItemValueOffset = 16;
        internal const uint StatusValidData = 0;    // PDH_CSTATUS_VALID_DATA
        internal const uint StatusNewData = 1;      // PDH_CSTATUS_NEW_DATA: valid, and different from the last sample

        /// <summary>
        /// The values of one counter by zone name, from the item array PDH filled in; items whose status isn't one
        /// of the two "valid" ones are left out. Nothing is read beyond <paramref name="bufferSize"/> bytes.
        /// </summary>
        internal static Dictionary<string, long> ReadItems(IntPtr buffer, uint bufferSize, uint count)
        {
            var values = new Dictionary<string, long>(StringComparer.Ordinal);
            if (buffer == IntPtr.Zero || (ulong)count * ItemSize > bufferSize)
                return values;

            for (var i = 0; i < count; i++)
            {
                var item = buffer + i * ItemSize;
                var status = (uint)Marshal.ReadInt32(item, ItemStatusOffset);
                if (status != StatusValidData && status != StatusNewData)
                    continue;

                var name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(item)) ?? string.Empty;
                values[name] = Marshal.ReadInt64(item, ItemValueOffset);
            }

            return values;
        }

        /// <summary>An open PDH query on the "Thermal Zone Information" counters of every zone.</summary>
        private sealed class Counters : IDisposable
        {
            // Raw 64-bit values, not scaled for display.
            private const uint ValueFormat = 0x00000400 /* PDH_FMT_LARGE */ | 0x00001000 /* PDH_FMT_NOSCALE */;
            private const uint PdhMoreData = 0x800007D2;
            private const uint PdhInvalidArgument = 0xC0000BBD;
            private const uint MaxBufferSize = 1024 * 1024;

            private IntPtr _query;
            private IntPtr _highPrecision;
            private IntPtr _whole;
            private IntPtr _buffer;
            private uint _bufferSize;

            private Counters(IntPtr query)
            {
                _query = query;
            }

            public static Counters TryOpen()
            {
                if (PdhOpenQueryW(null, IntPtr.Zero, out var query) != 0)
                    return null;

                var counters = new Counters(query);
                // The English names work on every display language. Windows versions without the high-precision
                // counter still have the whole-kelvin one.
                if (PdhAddEnglishCounterW(query, @"\Thermal Zone Information(*)\High Precision Temperature", IntPtr.Zero, out counters._highPrecision) != 0)
                    counters._highPrecision = IntPtr.Zero;
                if (PdhAddEnglishCounterW(query, @"\Thermal Zone Information(*)\Temperature", IntPtr.Zero, out counters._whole) != 0)
                    counters._whole = IntPtr.Zero;

                if (counters._highPrecision == IntPtr.Zero && counters._whole == IntPtr.Zero)
                {
                    counters.Dispose();
                    return null;
                }

                return counters;
            }

            public float? ReadHottest()
            {
                if (_query == IntPtr.Zero || PdhCollectQueryData(_query) != 0)
                    return null;

                var tenths = ReadValues(_highPrecision);
                var kelvin = ReadValues(_whole);

                var zones = new List<float?>(tenths.Count + kelvin.Count);
                foreach (var zone in tenths)
                    zones.Add(ToCelsius(zone.Value, kelvin.TryGetValue(zone.Key, out var whole) ? whole : (long?)null));
                foreach (var zone in kelvin)
                {
                    if (!tenths.ContainsKey(zone.Key))
                        zones.Add(ToCelsius(null, zone.Value));
                }

                return Hottest(zones);
            }

            // The valid values of one counter, by zone name.
            private Dictionary<string, long> ReadValues(IntPtr counter)
            {
                if (counter == IntPtr.Zero)
                    return ReadItems(IntPtr.Zero, 0, 0);

                var size = _bufferSize;
                var status = PdhGetFormattedCounterArrayW(counter, ValueFormat, ref size, out var count, _buffer);
                // A buffer that is too small is PDH_MORE_DATA, or on some Windows releases PDH_INVALID_ARGUMENT.
                if (status == PdhMoreData || (status == PdhInvalidArgument && _buffer != IntPtr.Zero))
                {
                    // Ask with no buffer at all: the size reported for a buffer that was merely too small is
                    // documented as unreliable.
                    size = 0;
                    status = PdhGetFormattedCounterArrayW(counter, ValueFormat, ref size, out count, IntPtr.Zero);
                    if (status != PdhMoreData || size == 0 || size > MaxBufferSize)
                        return ReadItems(IntPtr.Zero, 0, 0);

                    Grow(size);
                    size = _bufferSize;
                    status = PdhGetFormattedCounterArrayW(counter, ValueFormat, ref size, out count, _buffer);
                }

                return status == 0 ? ReadItems(_buffer, _bufferSize, count) : ReadItems(IntPtr.Zero, 0, 0);
            }

            private void Grow(uint size)
            {
                if (_buffer != IntPtr.Zero)
                    Marshal.FreeHGlobal(_buffer);
                _buffer = IntPtr.Zero;
                _bufferSize = 0;
                _buffer = Marshal.AllocHGlobal((int)size);
                _bufferSize = size;
            }

            public void Dispose()
            {
                if (_query != IntPtr.Zero)
                {
                    PdhCloseQuery(_query);
                    _query = IntPtr.Zero;
                }

                if (_buffer != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(_buffer);
                    _buffer = IntPtr.Zero;
                    _bufferSize = 0;
                }
            }

            [DllImport("pdh.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
            private static extern uint PdhOpenQueryW(string dataSource, IntPtr userData, out IntPtr query);

            [DllImport("pdh.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
            private static extern uint PdhAddEnglishCounterW(IntPtr query, string fullCounterPath, IntPtr userData, out IntPtr counter);

            [DllImport("pdh.dll", ExactSpelling = true)]
            private static extern uint PdhCollectQueryData(IntPtr query);

            [DllImport("pdh.dll", ExactSpelling = true)]
            private static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint bufferSize, out uint itemCount, IntPtr itemBuffer);

            [DllImport("pdh.dll", ExactSpelling = true)]
            private static extern uint PdhCloseQuery(IntPtr query);
        }
    }
}
