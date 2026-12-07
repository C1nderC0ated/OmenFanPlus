using LibreHardwareMonitor.Hardware;
using OmenFanPlus.Lib;
using Xunit;

namespace OmenFanPlus.Tests;

/// <summary>Which of a processor's temperature sensors becomes "the CPU temperature" after a library update.</summary>
public class CpuTemperaturePickTests
{
    private static CpuSensorValue Core(string name, float? value) => new(name, value, PerCore: true);
    private static CpuSensorValue Other(string name, float? value) => new(name, value, PerCore: false);

    // The temperature sensors LibreHardwareMonitor has for a four-core Intel processor.
    private static CpuSensorValue[] Intel(float? package, float? coreMax, params float?[] cores) =>
        new[]
        {
            Other("Core Max", coreMax),
            Other("Core Average", cores.Any(c => c != null) ? cores.Where(c => c != null).Average(c => c!.Value) : null),
            Core("CPU Core #1", cores.ElementAtOrDefault(0)),
            Core("CPU Core #2", cores.ElementAtOrDefault(1)),
            Core("CPU Core #3", cores.ElementAtOrDefault(2)),
            Core("CPU Core #4", cores.ElementAtOrDefault(3)),
            Other("CPU Package", package),
            Other("CPU Core #1 Distance to TjMax", cores.ElementAtOrDefault(0) is float c ? 100 - c : null),
        };

    [Fact]
    public void The_package_sensor_comes_first()
    {
        Assert.Equal(62f, TemperatureService.PickCpuTemperature(Intel(62f, 64f, 64f, 61f, 60f, 59f)));
    }

    [Fact]
    public void Without_a_package_reading_the_hottest_core_is_taken()
    {
        Assert.Equal(64f, TemperatureService.PickCpuTemperature(Intel(null, 64f, 64f, 61f, 60f, 59f)));
        // One core answering is enough for the library to have written "Core Max" in this update.
        Assert.Equal(61f, TemperatureService.PickCpuTemperature(Intel(null, 61f, null, 61f, null, null)));
    }

    [Fact]
    public void A_core_max_left_over_from_an_earlier_update_is_not_a_reading()
    {
        // No package and no core answered in this update. The library clears those sensors but leaves "Core Max"
        // at whatever it last wrote, which with the package read directly can be hours old (47 here, while the
        // processor may be at 90). Null sends the caller on to the ACPI zone instead.
        Assert.Null(TemperatureService.PickCpuTemperature(Intel(null, 47f, null, null, null, null)));
    }

    [Fact]
    public void A_package_reading_is_believed_whatever_the_cores_say()
    {
        Assert.Equal(88f, TemperatureService.PickCpuTemperature(Intel(88f, 47f, null, null, null, null)));
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(-5f)]
    [InlineData(float.NaN)]
    public void A_value_that_is_no_temperature_is_passed_over(float nonsense)
    {
        // The package says nonsense: fall through to the hottest core.
        Assert.Equal(64f, TemperatureService.PickCpuTemperature(Intel(nonsense, 64f, 64f, 61f, 60f, 59f)));
        // Everything says nonsense: no reading.
        Assert.Null(TemperatureService.PickCpuTemperature(Intel(nonsense, nonsense, nonsense, nonsense, nonsense, nonsense)));
        // A package value that is no temperature doesn't vouch for a left-over "Core Max" either.
        Assert.Null(TemperatureService.PickCpuTemperature(Intel(nonsense, 47f, null, null, null, null)));
    }

    [Fact]
    public void Ryzen_sensors_are_taken_in_their_order_of_preference()
    {
        var all = new[] { Other("Core (Tctl)", 71f), Other("CCDs Max (Tdie)", 66f), Other("Core (Tdie)", 61f), Other("Core (Tctl/Tdie)", 60f) };
        Assert.Equal(60f, TemperatureService.PickCpuTemperature(all));

        var withoutCombined = new[] { Other("Core (Tctl)", 71f), Other("CCDs Max (Tdie)", 66f), Other("Core (Tdie)", 61f) };
        Assert.Equal(61f, TemperatureService.PickCpuTemperature(withoutCombined));

        var tctlOnly = new[] { Other("CCDs Average (Tdie)", 50f), Other("Core (Tctl)", 71f) };
        Assert.Equal(71f, TemperatureService.PickCpuTemperature(tctlOnly));
    }

    [Fact]
    public void Older_AMD_processors_have_a_single_cores_sensor()
    {
        Assert.Equal(55f, TemperatureService.PickCpuTemperature(new[] { Other("CPU Cores", 55f) }));
    }

    [Fact]
    public void Sensors_the_list_does_not_name_are_ignored()
    {
        var sensors = new[] { Other("Core Average", 58f), Core("CPU Core #1", 60f), Other("Something Else", 70f) };
        Assert.Null(TemperatureService.PickCpuTemperature(sensors));
        Assert.Null(TemperatureService.PickCpuTemperature(Array.Empty<CpuSensorValue>()));
    }

    [Fact]
    public void Of_two_sensors_with_the_same_name_the_first_with_a_temperature_wins()
    {
        var sensors = new[] { Other("CPU Package", null), Other("CPU Package", 63f), Other("CPU Package", 70f) };
        Assert.Equal(63f, TemperatureService.PickCpuTemperature(sensors));
    }

    // ---- against sensors laid out the way the library lays them out ----------------------------------------

    private static FakeSensor Dts(string name, float? value) =>
        new(name, SensorType.Temperature, value, new FakeParameter("TjMax [°C]", 100f), new FakeParameter("TSlope [°C]", 1f));

    private static FakeSensor Plain(string name, SensorType type, float? value) => new(name, type, value);

    // LibreHardwareMonitor's IntelCpu: "Core Max" and "Core Average" without parameters, one sensor per core and
    // the package sensor with TjMax and slope, the distances to TjMax without, and a power sensor that is also
    // called "CPU Package".
    private static FakeProcessor IntelProcessor(float? package, float? coreMax, float? core1, float? core2) =>
        new(
            Plain("CPU Total", SensorType.Load, 12f),
            Plain("CPU Package", SensorType.Power, 14.5f),
            Plain("Core Max", SensorType.Temperature, coreMax),
            Plain("Core Average", SensorType.Temperature, coreMax),
            Dts("CPU Core #1", core1),
            Dts("CPU Core #2", core2),
            Dts("CPU Package", package),
            Plain("CPU Core #1 Distance to TjMax", SensorType.Temperature, core1 is float c1 ? 100 - c1 : null),
            Plain("CPU Core #2 Distance to TjMax", SensorType.Temperature, core2 is float c2 ? 100 - c2 : null));

    [Fact]
    public void An_Intel_processor_gives_its_package_temperature_and_never_its_package_power()
    {
        Assert.Equal(62f, TemperatureService.FindCpuTemperature(IntelProcessor(62f, 64f, 64f, 60f)));
        // 14.5 is watts: with no temperature anywhere it must not turn up as one.
        Assert.Null(TemperatureService.FindCpuTemperature(IntelProcessor(null, null, null, null)));
    }

    [Fact]
    public void An_Intel_processor_whose_package_gave_nothing_falls_back_to_a_fresh_core_max_only()
    {
        Assert.Equal(64f, TemperatureService.FindCpuTemperature(IntelProcessor(null, 64f, 64f, 60f)));
        Assert.Equal(60f, TemperatureService.FindCpuTemperature(IntelProcessor(null, 60f, null, 60f)));
        // The stale case: nothing answered, "Core Max" still holds 47 from an earlier update.
        Assert.Null(TemperatureService.FindCpuTemperature(IntelProcessor(null, 47f, null, null)));
    }

    [Fact]
    public void The_package_sensor_is_not_taken_for_a_core()
    {
        // It carries TjMax and slope like a core's sensor. If it counted as one, a package value that is no
        // temperature (0 here) would vouch for the left-over "Core Max".
        Assert.Null(TemperatureService.FindCpuTemperature(IntelProcessor(0f, 47f, null, null)));
    }

    [Fact]
    public void The_distances_to_TjMax_are_not_taken_for_cores()
    {
        // They are temperatures too and exist per core, but have no parameters; "Core Max" stays unbelieved
        // while the cores' own sensors are empty, whatever the distances hold.
        var processor = new FakeProcessor(
            Plain("Core Max", SensorType.Temperature, 47f),
            Dts("CPU Core #1", null),
            Dts("CPU Package", null),
            Plain("CPU Core #1 Distance to TjMax", SensorType.Temperature, 53f));
        Assert.Null(TemperatureService.FindCpuTemperature(processor));
    }

    [Fact]
    public void A_Ryzen_processor_is_read_as_before()
    {
        var processor = new FakeProcessor(
            Plain("Package", SensorType.Power, 30f),
            Plain("Core (Tctl/Tdie)", SensorType.Temperature, 58.5f),
            Plain("CCDs Max (Tdie)", SensorType.Temperature, 61f));
        Assert.Equal(58.5f, TemperatureService.FindCpuTemperature(processor));
    }

    [Fact]
    public void The_direct_read_stands_in_for_the_package_temperature_sensor_only()
    {
        var intel = IntelProcessor(62f, 64f, 64f, 60f);
        var found = PackageTemperature.FindSensor(intel);
        Assert.NotNull(found);
        Assert.Equal(SensorType.Temperature, found!.SensorType);
        Assert.Equal("CPU Package", found.Name);
        Assert.Equal(62f, found.Value);
    }

    [Fact]
    public void Processors_without_such_a_sensor_keep_to_the_library()
    {
        // AMD: no "CPU Package" temperature at all.
        var ryzen = new FakeProcessor(
            Plain("Package", SensorType.Power, 30f),
            Plain("Core (Tctl/Tdie)", SensorType.Temperature, 58.5f));
        Assert.Null(PackageTemperature.FindSensor(ryzen));

        // Only a power sensor of that name.
        Assert.Null(PackageTemperature.FindSensor(new FakeProcessor(Plain("CPU Package", SensorType.Power, 14.5f))));

        // A temperature of that name without TjMax and slope, or with other parameters, can't be worked out
        // from the register, so it isn't touched.
        Assert.Null(PackageTemperature.FindSensor(new FakeProcessor(Plain("CPU Package", SensorType.Temperature, 62f))));
        var otherParameters = new FakeSensor("CPU Package", SensorType.Temperature, 62f,
            new FakeParameter("Offset [°C]", 0f), new FakeParameter("TSlope [°C]", 1f));
        Assert.Null(PackageTemperature.FindSensor(new FakeProcessor(otherParameters)));
        var oneParameter = new FakeSensor("CPU Package", SensorType.Temperature, 62f, new FakeParameter("TjMax [°C]", 100f));
        Assert.Null(PackageTemperature.FindSensor(new FakeProcessor(oneParameter)));
    }

    // ---- stand-ins for the library's sensor objects ----------------------------------------------------------

    private sealed class FakeParameter : IParameter
    {
        public FakeParameter(string name, float value)
        {
            Name = name;
            Value = value;
            DefaultValue = value;
        }

        public float DefaultValue { get; }
        public string Description => "";
        public Identifier Identifier => throw new NotSupportedException();
        public bool IsDefault { get; set; } = true;
        public string Name { get; }
        public ISensor Sensor => throw new NotSupportedException();
        public float Value { get; set; }
        public void Accept(IVisitor visitor) { }
        public void Traverse(IVisitor visitor) { }
    }

    private sealed class FakeSensor : ISensor
    {
        public FakeSensor(string name, SensorType type, float? value, params IParameter[] parameters)
        {
            Name = name;
            SensorType = type;
            Value = value;
            Parameters = parameters;
        }

        public IControl Control => throw new NotSupportedException();
        public IHardware Hardware => throw new NotSupportedException();
        public Identifier Identifier => throw new NotSupportedException();
        public int Index => 0;
        public bool IsDefaultHidden => false;
        public float? Max => Value;
        public float? Min => Value;
        public string Name { get; set; }
        public IReadOnlyList<IParameter> Parameters { get; }
        public SensorType SensorType { get; }
        public float? Value { get; }
        public IEnumerable<SensorValue> Values => Array.Empty<SensorValue>();
        public TimeSpan ValuesTimeWindow { get; set; }
        public void ResetMin() { }
        public void ResetMax() { }
        public void ClearValues() { }
        public void Accept(IVisitor visitor) { }
        public void Traverse(IVisitor visitor) { }
    }

    private sealed class FakeProcessor : IHardware
    {
        public FakeProcessor(params ISensor[] sensors)
        {
            Sensors = sensors;
        }

        public HardwareType HardwareType => HardwareType.Cpu;
        public Identifier Identifier => throw new NotSupportedException();
        public string Name { get; set; } = "a processor";
        public IHardware Parent => throw new NotSupportedException();
        public ISensor[] Sensors { get; }
        public IHardware[] SubHardware => Array.Empty<IHardware>();
        public IDictionary<string, string> Properties => new Dictionary<string, string>();
        public event SensorEventHandler SensorAdded { add { } remove { } }
        public event SensorEventHandler SensorRemoved { add { } remove { } }
        public string GetReport() => "";
        public void Update() { }
        public void Accept(IVisitor visitor) { }
        public void Traverse(IVisitor visitor) { }
    }
}
