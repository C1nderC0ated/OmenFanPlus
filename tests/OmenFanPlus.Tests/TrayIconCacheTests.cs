using System.Drawing;
using System.Runtime.InteropServices;
using OmenFanPlus.Services;
using Xunit;

namespace OmenFanPlus.Tests;

public class TrayIconCacheTests
{
    // Whether Windows still knows the icon handle. An Icon made from a handle keeps returning the handle's
    // value after it was destroyed, so only asking the system tells.
    private static bool IsLiveIcon(IntPtr handle)
    {
        if (!GetIconInfo(handle, out var info))
            return false;

        // GetIconInfo hands out copies of the icon's two bitmaps, which the caller has to delete.
        if (info.Mask != IntPtr.Zero) DeleteObject(info.Mask);
        if (info.Color != IntPtr.Zero) DeleteObject(info.Color);
        return true;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        public int IsIcon;
        public int HotspotX;
        public int HotspotY;
        public IntPtr Mask;
        public IntPtr Color;
    }

    [DllImport("user32.dll")]
    private static extern bool GetIconInfo(IntPtr icon, out IconInfo info);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr handle);

    [Fact]
    public void The_same_number_at_the_same_size_is_the_same_icon()
    {
        using var cache = new TrayIconCache();
        var first = cache.Get("67", 16);
        var again = cache.Get("67", 16);

        // The caller compares references to decide whether the shell needs to hear about it.
        Assert.Same(first, again);
        Assert.Equal(1, cache.Count);
        Assert.Equal(16, first.Width);
        Assert.Equal(16, first.Height);
    }

    [Fact]
    public void Each_number_gets_an_icon_of_its_own_and_keeps_it()
    {
        using var cache = new TrayIconCache();
        var a = cache.Get("54", 16);
        var b = cache.Get("55", 16);
        var c = cache.Get("100", 16);

        Assert.NotSame(a, b);
        Assert.NotSame(b, c);
        Assert.NotEqual(a.Handle, b.Handle);
        Assert.Equal(3, cache.Count);

        // Going back to a number seen before draws nothing new.
        Assert.Same(a, cache.Get("54", 16));
        Assert.Same(c, cache.Get("100", 16));
        Assert.Equal(3, cache.Count);
        Assert.Equal(0, cache.RetiredCount);
    }

    [Fact]
    public void Another_icon_size_starts_over_and_the_old_icons_go_one_call_later()
    {
        using var cache = new TrayIconCache();
        var small = cache.Get("60", 16);
        var smallHandle = small.Handle;
        var otherHandle = cache.Get("61", 16).Handle;

        // Display scaling changed: the shell still shows "small" until the caller hands it the new icon.
        var large = cache.Get("60", 20);
        Assert.NotSame(small, large);
        Assert.Equal(20, large.Width);
        Assert.Equal(1, cache.Count);
        Assert.Equal(2, cache.RetiredCount);
        Assert.True(IsLiveIcon(smallHandle), "the icon the shell may still show was destroyed too early");
        Assert.True(IsLiveIcon(otherHandle));

        // The next call (a hit: nothing new is created) lets the old ones go.
        Assert.Same(large, cache.Get("60", 20));
        Assert.Equal(0, cache.RetiredCount);
        Assert.Equal(1, cache.Count);
        Assert.False(IsLiveIcon(smallHandle), "a retired icon handle was never destroyed");
        Assert.False(IsLiveIcon(otherHandle));
        Assert.True(IsLiveIcon(large.Handle));
    }

    [Fact]
    public void A_full_cache_starts_over_instead_of_growing()
    {
        using var cache = new TrayIconCache();
        for (var i = 0; i < TrayIconCache.Capacity; i++)
            cache.Get(i.ToString(), 16);
        Assert.Equal(TrayIconCache.Capacity, cache.Count);

        // A number it already holds is still served from the full cache.
        var held = cache.Get("5", 16);
        Assert.Equal(TrayIconCache.Capacity, cache.Count);
        Assert.Equal(0, cache.RetiredCount);

        var heldHandle = held.Handle;
        var extra = cache.Get("900", 16);
        Assert.Equal(1, cache.Count);
        Assert.Equal(TrayIconCache.Capacity, cache.RetiredCount);
        Assert.NotSame(held, extra);
        Assert.True(IsLiveIcon(heldHandle));

        Assert.Same(extra, cache.Get("900", 16));
        Assert.Equal(0, cache.RetiredCount);
        Assert.False(IsLiveIcon(heldHandle));
        Assert.True(IsLiveIcon(extra.Handle));
    }

    [Fact]
    public void Clear_destroys_every_icon_and_the_cache_can_be_used_again()
    {
        using var cache = new TrayIconCache();
        var before = cache.Get("70", 16);
        var retiredHandle = before.Handle;
        var currentHandle = cache.Get("71", 24).Handle;     // leaves "70" retired
        Assert.True(IsLiveIcon(retiredHandle));

        cache.Clear();
        Assert.Equal(0, cache.Count);
        Assert.Equal(0, cache.RetiredCount);
        Assert.False(IsLiveIcon(retiredHandle));
        Assert.False(IsLiveIcon(currentHandle));

        var after = cache.Get("70", 16);
        Assert.NotSame(before, after);
        Assert.Equal(1, cache.Count);
        Assert.True(IsLiveIcon(after.Handle));
    }

    [Fact]
    public void A_disposed_cache_has_destroyed_its_icons_and_refuses_to_hand_out_more()
    {
        var cache = new TrayIconCache();
        var handle = cache.Get("50", 16).Handle;
        Assert.True(IsLiveIcon(handle));

        cache.Dispose();
        cache.Dispose();    // twice is fine
        Assert.Equal(0, cache.Count);
        Assert.False(IsLiveIcon(handle));
        Assert.Throws<ObjectDisposedException>(() => cache.Get("50", 16));
    }

    [Fact]
    public void A_size_too_small_to_draw_is_refused_and_leaves_nothing_behind()
    {
        using var cache = new TrayIconCache();
        Assert.Throws<ArgumentOutOfRangeException>(() => cache.Get("50", 4));
        Assert.Equal(0, cache.Count);
    }

    [Theory]
    [InlineData(67.4f, "67")]
    [InlineData(48.6f, "49")]
    [InlineData(100f, "100")]
    [InlineData(-12f, "0")]
    [InlineData(1234f, "999")]
    public void The_label_is_the_temperature_in_whole_degrees_within_three_digits(float temperature, string expected)
    {
        Assert.Equal(expected, TrayIconRenderer.Label(temperature));
    }

    [Fact]
    public void Drawing_from_the_label_gives_the_picture_drawing_from_the_temperature_gave()
    {
        using var fromTemperature = TrayIconRenderer.Render(67.4f, 20);
        using var fromLabel = TrayIconRenderer.Render("67", 20);
        for (var y = 0; y < 20; y++)
        for (var x = 0; x < 20; x++)
            Assert.Equal(fromTemperature.GetPixel(x, y), fromLabel.GetPixel(x, y));
    }

    [Fact]
    public void The_cached_icon_holds_the_badge_with_its_digits()
    {
        using var cache = new TrayIconCache();
        using var fromIcon = cache.Get("88", 32).ToBitmap();

        Assert.Equal(32, fromIcon.Width);
        Assert.Equal(32, fromIcon.Height);
        var white = 0;
        var purple = 0;
        for (var y = 0; y < 32; y++)
        for (var x = 0; x < 32; x++)
        {
            var c = fromIcon.GetPixel(x, y);
            if (c.R > 230 && c.G > 230 && c.B > 230) white++;
            else if (Math.Abs(c.R - TrayIconRenderer.Accent.R) < 8 && Math.Abs(c.G - TrayIconRenderer.Accent.G) < 8 &&
                     Math.Abs(c.B - TrayIconRenderer.Accent.B) < 8) purple++;
        }
        Assert.True(white > 20, $"only {white} white pixels: no digits in the icon");
        Assert.True(purple > white, $"{purple} purple against {white} white pixels: the badge should be mostly purple");
    }
}
