namespace Mnemosyne.UiTests;

/// <summary>
/// Settings that a real version 1.1 wrote. They are locked to one computer and user, so they can't be part of the code:
/// name a COPY of a version 1 settings folder in MNEMOSYNE_OLD_SETTINGS to run this. The test works on another copy.
/// </summary>
public class UpgradeTests
{
    static readonly string? old = Environment.GetEnvironmentVariable("MNEMOSYNE_OLD_SETTINGS");

    sealed class OldSettingsFact : UiFactAttribute
    {
        public OldSettingsFact() => Skip ??= string.IsNullOrEmpty(old) ? "Name a copy of a version 1 settings folder in MNEMOSYNE_OLD_SETTINGS." : null;
    }

    [OldSettingsFact]
    public void Real_version_1_settings_and_key_carry_over()
    {
        string folder = Directory.CreateTempSubdirectory("mnemosyne-upgrade-").FullName;
        try
        {
            foreach (string name in new[] { "settings.json", "Local State", "recovery.mnem", "recovery.json" })
                if (File.Exists(Path.Combine(old!, name))) File.Copy(Path.Combine(old!, name), Path.Combine(folder, name));
            byte[] before = File.ReadAllBytes(Path.Combine(folder, "settings.json"));
            using (var app = new Driver(folder, size: (1366, 768)))
            {
                app.Shot("upgraded");
                app.Press("Ctrl+K");
                app.Shot("upgraded-ai");
                Assert.True(app.Find("set-key-remove").Current.IsEnabled, "the saved key was not found");
                app.Press("Esc");
                app.Close();
            }
            Assert.Equal(before, File.ReadAllBytes(Path.Combine(folder, "settings.json"))); // version 1 can still use its own file
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
