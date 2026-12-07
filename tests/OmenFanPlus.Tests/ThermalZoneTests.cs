using System.Runtime.InteropServices;
using OmenFanPlus.Lib;
using Xunit;

namespace OmenFanPlus.Tests;

public class ThermalZoneTests
{
    [Fact]
    public void The_high_precision_counter_is_in_tenths_of_a_kelvin()
    {
        // \_TZ.TZ01 on the OMEN 15-dc1xxx: 3472 is 347.2 K.
        var celsius = AcpiThermalZone.ToCelsius(tenthsOfKelvin: 3472, kelvin: 347);
        Assert.NotNull(celsius);
        Assert.Equal(74.05f, celsius!.Value, 2);
    }

    [Fact]
    public void Without_a_high_precision_value_the_whole_kelvin_counter_is_used()
    {
        Assert.Equal(73.85f, AcpiThermalZone.ToCelsius(null, 347)!.Value, 2);
        Assert.Equal(73.85f, AcpiThermalZone.ToCelsius(0, 347)!.Value, 2);
        Assert.Equal(73.85f, AcpiThermalZone.ToCelsius(-5, 347)!.Value, 2);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(0L, 0L)]
    [InlineData(null, 0L)]
    [InlineData(0L, null)]
    [InlineData(-1L, -1L)]
    public void A_zone_without_a_value_has_no_temperature(long? tenths, long? kelvin)
    {
        Assert.Null(AcpiThermalZone.ToCelsius(tenths, kelvin));
    }

    [Fact]
    public void What_WMI_hands_over_gives_the_number_the_counter_itself_gives()
    {
        // WMI delivers the two properties as boxed unsigned 32-bit numbers; PDH delivers 64-bit values.
        object highPrecision = 3472u;
        object kelvin = 347u;
        Assert.Equal(AcpiThermalZone.ToCelsius(3472L, 347L), AcpiThermalZone.FromWmi(highPrecision, kelvin));
        Assert.Equal(74.05f, AcpiThermalZone.FromWmi(highPrecision, kelvin)!.Value, 2);
    }

    [Fact]
    public void A_WMI_zone_without_a_high_precision_value_falls_back_to_whole_kelvin()
    {
        Assert.Equal(73.85f, AcpiThermalZone.FromWmi(0u, 347u)!.Value, 2);
        Assert.Equal(73.85f, AcpiThermalZone.FromWmi(null, 347u)!.Value, 2);
    }

    [Fact]
    public void WMI_values_that_are_missing_or_of_another_type_are_no_value()
    {
        Assert.Null(AcpiThermalZone.FromWmi(null, null));
        Assert.Null(AcpiThermalZone.FromWmi(0u, 0u));
        // Only what WMI really delivers is taken, as before 2.4: a boxed long, int or string is not a reading.
        Assert.Null(AcpiThermalZone.FromWmi(3472L, 347L));
        Assert.Null(AcpiThermalZone.FromWmi(3472, 347));
        Assert.Null(AcpiThermalZone.FromWmi("3472", "347"));
    }

    // ---- the item array PDH fills in --------------------------------------------------------------------

    private sealed class ItemBuffer : IDisposable
    {
        private readonly List<IntPtr> _names = new();

        public IntPtr Pointer { get; }
        public uint Size { get; }

        public ItemBuffer(params (string? Name, uint Status, long Value)[] items)
        {
            Size = (uint)(items.Length * AcpiThermalZone.ItemSize);
            Pointer = Marshal.AllocHGlobal((int)Math.Max(Size, 1));
            for (var i = 0; i < items.Length; i++)
            {
                var item = Pointer + i * AcpiThermalZone.ItemSize;
                var name = items[i].Name == null ? IntPtr.Zero : Marshal.StringToHGlobalUni(items[i].Name);
                _names.Add(name);
                Marshal.WriteIntPtr(item, name);
                Marshal.WriteInt32(item, AcpiThermalZone.ItemStatusOffset, unchecked((int)items[i].Status));
                Marshal.WriteInt64(item, AcpiThermalZone.ItemValueOffset, items[i].Value);
            }
        }

        public void Dispose()
        {
            foreach (var name in _names)
                Marshal.FreeHGlobal(name);
            Marshal.FreeHGlobal(Pointer);
        }
    }

    [Fact]
    public void Items_are_read_by_zone_name()
    {
        using var buffer = new ItemBuffer((@"\_TZ.TZ01", 0u, 3472L), (@"\_TZ.TZ02", 0u, 3181L));
        var values = AcpiThermalZone.ReadItems(buffer.Pointer, buffer.Size, 2);

        Assert.Equal(2, values.Count);
        Assert.Equal(3472L, values[@"\_TZ.TZ01"]);
        Assert.Equal(3181L, values[@"\_TZ.TZ02"]);
    }

    [Fact]
    public void Both_valid_statuses_count_and_every_other_status_leaves_the_item_out()
    {
        using var buffer = new ItemBuffer(
            ("valid", AcpiThermalZone.StatusValidData, 3000L),
            ("new", AcpiThermalZone.StatusNewData, 3100L),
            ("invalid", 0xC0000BBAu, 3200L),    // PDH_CSTATUS_INVALID_DATA
            ("no instance", 0x800007D1u, 3300L)); // PDH_CSTATUS_NO_INSTANCE
        var values = AcpiThermalZone.ReadItems(buffer.Pointer, buffer.Size, 4);

        Assert.Equal(new[] { "new", "valid" }, values.Keys.OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal(3000L, values["valid"]);
        Assert.Equal(3100L, values["new"]);
    }

    [Fact]
    public void Nothing_is_read_past_the_end_of_the_buffer()
    {
        using var buffer = new ItemBuffer(("a", 0u, 1L), ("b", 0u, 2L));

        // A count that doesn't fit the buffer is refused outright rather than read as far as it goes.
        Assert.Empty(AcpiThermalZone.ReadItems(buffer.Pointer, buffer.Size, 3));
        Assert.Empty(AcpiThermalZone.ReadItems(buffer.Pointer, buffer.Size - 1, 2));
        Assert.Empty(AcpiThermalZone.ReadItems(IntPtr.Zero, 1024, 2));
        Assert.Empty(AcpiThermalZone.ReadItems(buffer.Pointer, buffer.Size, 0));
        Assert.Equal(2, AcpiThermalZone.ReadItems(buffer.Pointer, buffer.Size, 2).Count);
    }

    [Fact]
    public void An_item_without_a_name_is_kept_under_an_empty_one()
    {
        using var buffer = new ItemBuffer((null, 0u, 3472L));
        var values = AcpiThermalZone.ReadItems(buffer.Pointer, buffer.Size, 1);
        Assert.Equal(3472L, values[""]);
    }

    [Fact]
    public void The_item_layout_is_the_one_PDH_documents_for_a_64_bit_value()
    {
        // PDH_FMT_COUNTERVALUE_ITEM_W: LPWSTR szName; then PDH_FMT_COUNTERVALUE { DWORD CStatus; union { LONGLONG ... } }.
        Assert.Equal(24, AcpiThermalZone.ItemSize);
        Assert.Equal(8, AcpiThermalZone.ItemStatusOffset);
        Assert.Equal(16, AcpiThermalZone.ItemValueOffset);
    }

    [Fact]
    public void The_hottest_believable_zone_wins()
    {
        Assert.Equal(81f, AcpiThermalZone.Hottest(new float?[] { 45f, 81f, 60f }));
    }

    [Fact]
    public void Zones_that_report_nonsense_are_left_out()
    {
        // 0 K placeholders (-273.15 °C), exactly 0, and anything from 125 °C up.
        Assert.Equal(62f, AcpiThermalZone.Hottest(new float?[] { -273.15f, 0f, 62f, 125f, 3276.7f, null }));
        Assert.Equal(124.9f, AcpiThermalZone.Hottest(new float?[] { 124.9f, 125f }));
    }

    [Fact]
    public void No_believable_zone_means_no_reading()
    {
        Assert.Null(AcpiThermalZone.Hottest(Array.Empty<float?>()));
        Assert.Null(AcpiThermalZone.Hottest(new float?[] { null, 0f, -5f, 200f, float.NaN }));
    }
}
