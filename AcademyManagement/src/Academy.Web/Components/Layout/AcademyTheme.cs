using MudBlazor;

namespace Academy.Web.Components.Layout;

internal static class AcademyTheme
{
    internal static MudTheme Default { get; } = new()
    {
        PaletteLight = new PaletteLight
        {
            Primary = "#245cb6", DrawerBackground = "#152741", DrawerText = "#e3eaf5",
            DrawerIcon = "#adbed3", Background = "#f4f6fa", Surface = "#ffffff",
            TextPrimary = "#17243a", TextSecondary = "#607087", Divider = "#e1e7ef",
            AppbarBackground = "#ffffff", AppbarText = "#17243a",
            Success = "#18764f", Warning = "#8d580c", Error = "#a12b37"
        },
        LayoutProperties = new LayoutProperties { DefaultBorderRadius = "7px", DrawerWidthLeft = "244px" },
        Typography = new Typography
        {
            Default = new DefaultTypography { FontFamily = ["system-ui", "Segoe UI", "sans-serif"], FontSize = "0.875rem" }
        }
    };
}
