using System.Text;
using IronManEnv.Core;
using IronManEnv.Workspace;
using Xunit;
using Xunit.Abstractions;

namespace IronManEnv.Tests.Workspace;

public sealed class WindowsDisplayServiceTests
{
    private readonly ITestOutputHelper _output;

    public WindowsDisplayServiceTests(ITestOutputHelper output) => _output = output;

    /// <summary>
    /// Read-only smoke test of the real display service. It intentionally makes no assumption about
    /// how many monitors the machine currently has (the exact list is printed for diagnostics) and
    /// never writes display settings.
    /// </summary>
    [Fact]
    public void GetDisplays_returns_consistent_physical_work_areas_for_the_live_machine()
    {
        var displays = new WindowsDisplayService().GetDisplays();

        _output.WriteLine($"{displays.Count} active display(s):");
        foreach (DisplayInfo d in displays)
        {
            _output.WriteLine(
                $"  id={d.Id} label='{d.Label}' monitor='{d.MonitorName}' work=({d.X},{d.Y}) {d.Width}x{d.Height} " +
                $"primary={d.IsPrimary} portrait={d.IsPortrait} rotation={d.RotationDegrees}");
        }

        Assert.NotEmpty(displays);
        Assert.Equal(displays.Count, displays.Select(d => d.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(1, displays.Count(d => d.IsPrimary));

        Assert.All(displays, d =>
        {
            Assert.StartsWith(@"\\.\", d.Id);
            Assert.Equal(d.Id, d.DeviceName);
            Assert.True(d.Width > 0, $"{d.Id} has no usable width");
            Assert.True(d.Height > 0, $"{d.Id} has no usable height");
            Assert.Contains("Display ", d.Label);
            Assert.Contains("×", d.Label);
            Assert.True(d.RotationDegrees is 0 or 90 or 180 or 270, $"{d.Id} reported rotation {d.RotationDegrees}");
            Assert.True(d.X + d.Width > 0 && d.Y + d.Height > 0, $"{d.Id} is entirely off the virtual screen");
            if (d.RotationDegrees is 90 or 270) Assert.True(d.IsPortrait, $"{d.Id} is rotated {d.RotationDegrees}° but not marked portrait");
            if (d.RotationDegrees == 180) Assert.False(d.IsPortrait);
            if (d.IsPrimary) Assert.Contains("Primary", d.Label);
            else Assert.DoesNotContain("Primary", d.Label);
        });

        // The label must advertise the portrait state of a rotated screen so the settings UI can show it.
        foreach (DisplayInfo portrait in displays.Where(d => d.IsPortrait))
        {
            Assert.Contains("Portrait", portrait.Label);
        }
        foreach (DisplayInfo landscape in displays.Where(d => !d.IsPortrait))
        {
            Assert.Contains("Landscape", landscape.Label);
        }
    }

    // ---- Pure label/rotation helpers --------------------------------------------------------------------------------

    [Theory]
    [InlineData(1, true, 0, false, 1920, 1020, "Display 1 · Primary · Landscape · 1920×1020")]
    [InlineData(2, false, 90, true, 1080, 1920, "Display 2 · Portrait · 1080×1920")]
    [InlineData(3, false, 180, false, 1920, 1080, "Display 3 · Landscape (flipped) · 1920×1080")]
    [InlineData(4, false, 270, true, 1080, 1872, "Display 4 · Portrait (flipped) · 1080×1872")]
    public void FormatLabel_is_human_readable_and_marks_primary_flipped_and_portrait(
        int number, bool primary, int rotation, bool portrait, int width, int height, string expected)
    {
        Assert.Equal(expected, WindowsDisplayService.FormatLabel(number, primary, rotation, portrait, width, height));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(90, true)]
    [InlineData(180, false)]
    [InlineData(270, true)]
    public void IsPortraitRotation_is_true_for_quarter_turns(int rotation, bool expected)
    {
        Assert.Equal(expected, WindowsDisplayService.IsPortraitRotation(rotation));
    }

    // ---- EDID parser ------------------------------------------------------------------------------------------------

    private static byte[] EdidWithDescriptor(int descriptorIndex, byte tag, string text)
    {
        var edid = new byte[128];
        edid[0] = 0x00;
        for (int i = 1; i <= 6; i++) edid[i] = 0xFF;
        edid[7] = 0x00;

        int offset = 54 + descriptorIndex * 18;
        edid[offset] = 0x00;
        edid[offset + 1] = 0x00;
        edid[offset + 2] = 0x00;
        edid[offset + 3] = tag;
        edid[offset + 4] = 0x00;
        byte[] bytes = Encoding.ASCII.GetBytes(text);
        Array.Copy(bytes, 0, edid, offset + 5, Math.Min(bytes.Length, 13));
        return edid;
    }

    [Fact]
    public void ParseEdidMonitorName_extracts_the_name_descriptor()
    {
        var edid = EdidWithDescriptor(0, 0xFC, "Test Panel 27\n");

        Assert.Equal("Test Panel 27", WindowsDisplayService.ParseEdidMonitorName(edid));
    }

    [Fact]
    public void ParseEdidMonitorName_scans_all_four_descriptors()
    {
        var edid = EdidWithDescriptor(0, 0xFC, "First name\n");
        // Overwrite the first descriptor with a range-limits descriptor, and put the name into the last slot.
        var edidLast = EdidWithDescriptor(3, 0xFC, "PHL 241P\n");
        // Copy the name descriptor into the third slot of the first array too.
        Array.Copy(edid, 54, edidLast, 54, 18);
        // First slot = 0xFD (range limits), second = 0xFE (string), third = a 0xFC name, fourth = another 0xFC name.
        edidLast[54 + 3] = 0xFD;
        edidLast[72 + 3] = 0xFE;
        edidLast[90 + 3] = 0xFC;

        Assert.Equal("PHL 241P", WindowsDisplayService.ParseEdidMonitorName(edidLast));
        Assert.Equal("First name", WindowsDisplayService.ParseEdidMonitorName(edid));
    }

    [Fact]
    public void ParseEdidMonitorName_returns_empty_for_missing_invalid_or_short_data()
    {
        Assert.Equal("", WindowsDisplayService.ParseEdidMonitorName(null));
        Assert.Equal("", WindowsDisplayService.ParseEdidMonitorName(new byte[64]));

        var noHeader = EdidWithDescriptor(0, 0xFC, "Test Panel 2\n");
        noHeader[0] = 0x12;
        Assert.Equal("", WindowsDisplayService.ParseEdidMonitorName(noHeader));

        var noName = EdidWithDescriptor(0, 0xFE, "Some string\n");
        Assert.Equal("", WindowsDisplayService.ParseEdidMonitorName(noName));
    }

    // ---- LayoutMath integration with a fake display service ----------------------------------------------------------

    [Fact]
    public void LayoutMath_with_fake_display_service_maps_fractions_onto_the_portrait_work_area_and_non_zero_origin()
    {
        IDisplayService service = new FakeDisplayService(WorkspaceTestData.ThreeDisplays);
        IReadOnlyList<DisplayInfo> displays = service.GetDisplays();
        DisplayInfo portrait = displays.Single(d => d.IsPortrait);

        PixelRect full = LayoutMath.ToPixels(portrait, WorkspaceTestData.Placement(portrait.Id));
        Assert.Equal(new PixelRect(3840, 0, 1080, 1872), full);

        PixelRect lowerHalf = LayoutMath.ToPixels(
            portrait,
            WorkspaceTestData.Placement(portrait.Id, x: 0, y: 0.5, width: 1, height: 0.5));
        Assert.Equal(new PixelRect(3840, 936, 1080, 936), lowerHalf);

        PixelRect quarter = LayoutMath.ToPixels(
            portrait,
            WorkspaceTestData.Placement(portrait.Id, x: 0.25, y: 0.5, width: 0.5, height: 0.25));
        Assert.Equal(new PixelRect(4110, 936, 540, 468), quarter);

        PixelRect onSecondary = LayoutMath.ToPixels(
            displays.Single(d => d.Id == WorkspaceTestData.Secondary.Id),
            WorkspaceTestData.Placement(WorkspaceTestData.Secondary.Id, x: 0.5, y: 0, width: 0.5, height: 1));
        Assert.Equal(new PixelRect(2880, 0, 960, 1032), onSecondary);
    }
}
