using Microsoft.Win32;

namespace NetWatchr.Platform.Tests;

/// <summary><b>What breaks if this fails:</b> a driven run changes the window of the game somebody plays, or loses their settings.</summary>
public sealed class WindowMemoryTests
{
    [Fact]
    public void ARunsWindowIsForgottenAndNothingElseIs()
    {
        string company = "NetWatchr.Tests " + Guid.NewGuid().ToString("N");
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(@"Software\" + company + @"\Example");
        try
        {
            key.SetValue("Screenmanager Resolution Width_h1", 2560, RegistryValueKind.DWord);
            key.SetValue("volume_h3", 5, RegistryValueKind.DWord);
            using (WindowMemory.Keep(company, "Example"))
            {
                key.SetValue("Screenmanager Resolution Width_h1", 1280, RegistryValueKind.DWord);
                key.SetValue("Screenmanager Fullscreen mode_h2", 3, RegistryValueKind.DWord);
                key.SetValue("volume_h3", 7, RegistryValueKind.DWord);
            }
            key.GetValueNames().Should().BeEquivalentTo("Screenmanager Resolution Width_h1", "volume_h3");
            key.GetValue("Screenmanager Resolution Width_h1").Should().Be(2560);
            key.GetValue("volume_h3").Should().Be(7, "only the window is put back");
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(@"Software\" + company);
        }
    }

    [Fact]
    public void AGameThatNeverRanIsFine()
    {
        string company = "NetWatchr.Tests " + Guid.NewGuid().ToString("N");
        WindowMemory.Keep(company, "Example").Dispose();
        Registry.CurrentUser.OpenSubKey(@"Software\" + company).Should().BeNull();
    }
}
