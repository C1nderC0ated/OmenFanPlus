using OmenFanPlus.Lib;
using Xunit;

namespace OmenFanPlus.Tests;

public class PackageTemperatureTests
{
    [Theory]
    // IA32_PACKAGE_THERM_STATUS as read on the OMEN 15-dc1xxx (i5-9300H, TjMax 100 °C).
    [InlineData(0x88160A82u, 78f)]      // 22 below TjMax
    [InlineData(0x881E0A82u, 70f)]      // 30 below TjMax
    [InlineData(0x80000000u, 100f)]     // at TjMax
    [InlineData(0x807F0000u, -1f)]      // 127 below: no temperature, see below
    public void The_temperature_is_TjMax_minus_the_distance_in_bits_16_to_22(uint eax, float expected)
    {
        var value = PackageTemperature.Decode(eax, tjMax: 100f, slope: 1f);
        if (expected < 0)
            Assert.Null(value);
        else
            Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData(0x08160A82u)]   // the same reading with the valid bit clear
    [InlineData(0x00000000u)]   // what a module that isn't loaded hands back
    [InlineData(0x7FFFFFFFu)]
    public void A_reading_the_processor_does_not_mark_valid_is_refused(uint eax)
    {
        Assert.Null(PackageTemperature.Decode(eax, tjMax: 100f, slope: 1f));
    }

    [Fact]
    public void Only_the_seven_distance_bits_count()
    {
        // Every other bit set (status and log flags, the resolution field) must not move the result.
        var plain = PackageTemperature.Decode(0x80140000u, 100f, 1f);
        var noisy = PackageTemperature.Decode(0x80140000u | 0x7F80FFFFu, 100f, 1f);
        Assert.Equal(80f, plain);
        Assert.Equal(plain, noisy);
    }

    [Theory]
    [InlineData(105f, 1f, 85f)]     // another TjMax
    [InlineData(100f, 0.5f, 90f)]   // the library's slope parameter is applied
    public void TjMax_and_slope_come_from_the_caller(float tjMax, float slope, float expected)
    {
        Assert.Equal(expected, PackageTemperature.Decode(0x80140000u, tjMax, slope));   // 20 below
    }

    [Theory]
    [InlineData(20f, 1f)]               // 20 - 20 = 0: the sensor lookup doesn't accept 0 either
    [InlineData(10f, 1f)]               // below zero
    [InlineData(float.NaN, 1f)]
    [InlineData(100f, float.NaN)]
    [InlineData(float.PositiveInfinity, 1f)]
    public void A_result_that_is_no_temperature_is_refused(float tjMax, float slope)
    {
        Assert.Null(PackageTemperature.Decode(0x80140000u, tjMax, slope));
    }

    [Fact]
    public void The_register_and_the_sensor_it_stands_in_for()
    {
        Assert.Equal(0x1B1u, PackageTemperature.ThermStatusMsr);
        Assert.Equal("CPU Package", PackageTemperature.SensorName);
    }
}
