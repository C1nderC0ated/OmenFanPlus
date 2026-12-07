using System;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.PawnIo;

namespace OmenFanPlus.Lib
{
    /// <summary>
    /// The Intel package temperature with a single MSR read through PawnIO.
    ///
    /// LibreHardwareMonitor can only refresh a processor as a whole: every core's temperature, clock and voltage
    /// (moving the thread onto each core in turn, with a 1 ms sleep per core for the clocks) and the power
    /// counters. On a four-core i5-9300H that is about 80 ms and 0.5 ms of CPU time per reading. The app shows
    /// one number, the package temperature, and that is one register (IA32_PACKAGE_THERM_STATUS), the same from
    /// whichever core of the package reads it: about 0.04 ms for the read itself, about 0.1 ms for a whole
    /// reading through <see cref="TemperatureService"/>.
    ///
    /// The value is worked out from the library's own TjMax and slope for its "CPU Package" sensor, and
    /// <see cref="TemperatureService"/> relies on it only after it has agreed with the library's reading
    /// several times (see <see cref="AgreementGate"/>).
    /// </summary>
    internal sealed class PackageTemperature : IDisposable
    {
        /// <summary>IA32_PACKAGE_THERM_STATUS: bit 31 says the reading is valid, bits 22:16 are the degrees below TjMax.</summary>
        internal const uint ThermStatusMsr = 0x1B1;

        /// <summary>The library's name for the sensor this stands in for.</summary>
        internal const string SensorName = "CPU Package";

        private readonly ISensor _sensor;
        private IntelMsr _msr;

        private PackageTemperature(ISensor sensor, IntelMsr msr)
        {
            _sensor = sensor;
            _msr = msr;
        }

        /// <summary>
        /// The library's package temperature sensor of this processor, or null if it has none: an AMD
        /// processor, or an Intel one too old to have the register.
        /// </summary>
        public static ISensor FindSensor(IHardware processor)
        {
            foreach (var sensor in processor.Sensors)
            {
                // The power sensors include a "CPU Package" too; only the temperature has TjMax and slope.
                if (sensor.SensorType == SensorType.Temperature && sensor.Name == SensorName && HasTjMaxAndSlope(sensor))
                    return sensor;
            }

            return null;
        }

        /// <summary>
        /// Whether the sensor carries the two parameters of a digital thermal sensor read from a register: the
        /// package sensor and each core's own sensor do, the values worked out from them don't.
        /// </summary>
        internal static bool HasTjMaxAndSlope(ISensor sensor)
        {
            var parameters = sensor.Parameters;
            return parameters != null && parameters.Count == 2 &&
                   parameters[0].Name.StartsWith("TjMax", StringComparison.Ordinal) &&
                   parameters[1].Name.StartsWith("TSlope", StringComparison.Ordinal);
        }

        /// <summary>
        /// Opens a PawnIO handle of its own, beside the library's (each loads the same MSR module). Null if
        /// that isn't possible; whether reads through it work shows in <see cref="Read"/>.
        /// </summary>
        public static PackageTemperature TryOpen(ISensor sensor)
        {
            try
            {
                return new PackageTemperature(sensor, new IntelMsr());
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>What the library's last update of the processor read for the same sensor.</summary>
        public float? LibraryValue => _sensor.Value;

        /// <summary>The package temperature in °C, or null if the register couldn't be read or isn't valid right now.</summary>
        public float? Read()
        {
            var msr = _msr;
            if (msr == null)
                return null;

            try
            {
                // Without a loaded module the library hands back zeros, which Decode refuses (valid bit clear).
                if (!msr.ReadMsr(ThermStatusMsr, out uint eax, out _))
                    return null;

                var parameters = _sensor.Parameters;
                return Decode(eax, parameters[0].Value, parameters[1].Value);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Temperature = TjMax - slope x (degrees below TjMax). Null when the processor marks the reading as
        /// not valid, or when the result is no temperature (the same rule the sensor lookup applies).
        /// </summary>
        internal static float? Decode(uint eax, float tjMax, float slope)
        {
            if ((eax & 0x80000000u) == 0)
                return null;

            var belowTjMax = (eax >> 16) & 0x7F;
            var value = tjMax - slope * belowTjMax;
            return !float.IsNaN(value) && !float.IsInfinity(value) && value > 0 ? value : null;
        }

        public void Dispose()
        {
            var msr = _msr;
            _msr = null;
            try
            {
                msr?.Close();
            }
            catch (Exception)
            {
                // Closing a handle at exit must not get in the way of the rest of the shutdown.
            }
        }
    }
}
