using System.Text.Json;
using Polyglotte.Core.Audio;
using Polyglotte.Core.Config;

namespace Polyglotte.Core.Tests.Config;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "polyglotte-tests-" + Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(_dir, "sub", "settings.json");

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public void Settings_MissingFile_Defaults()
    {
        var s = new SettingsStore(FilePath).Load();
        Assert.Equal(new AppSettings(), s);
        Assert.Equal("en", s.OutboundTarget);
        Assert.Equal(-50, s.InboundGate.ThresholdDbfs);
        Assert.Equal(0.8f, s.DubVolume);
        Assert.Equal(1f, s.OriginalVoicesVolume);
        Assert.Null(s.DiscordVolumeRestore);
    }

    [Fact]
    public void Settings_Corrupt_BackedUpAndDefaults()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath + ".bak", "old");
        File.WriteAllText(FilePath, "{ not json");
        var s = new SettingsStore(FilePath).Load();
        Assert.Equal(new AppSettings(), s);
        Assert.False(File.Exists(FilePath));
        Assert.Equal("{ not json", File.ReadAllText(FilePath + ".bak"));
    }

    [Fact]
    public void Settings_RoundTrip()
    {
        var store = new SettingsStore(FilePath);
        var s = new AppSettings
        {
            OutboundTarget = "de",
            HeadsetDeviceId = "{abc}",
            HeadsetDeviceName = "Haut-parleurs (USB Headset)",
            DubEnabled = true,
            OutboundGate = new GateOptions(-40, 100, 200),
            Glossary = "Dragonspire = Dragonspire",
            PreferredDeviceHint = "USB Headset",
            CumulativeCostUsd = 1.2345m,
            EncryptedApiKey = "AAEC",
            TranslationFontSize = 22,
        };
        store.Save(s);
        Assert.Equal(s, store.Load());
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(FilePath)!, "*.tmp"));
        Assert.Contains("\n", File.ReadAllText(FilePath));
    }

    [Fact]
    public void Settings_Save_OverwritesExisting()
    {
        var store = new SettingsStore(FilePath);
        store.Save(new AppSettings { OutboundTarget = "de" });
        store.Save(new AppSettings { OutboundTarget = "pl" });
        Assert.Equal("pl", store.Load().OutboundTarget);
    }

    [Fact]
    public void Settings_PartialJson_FillsDefaults()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, "{\"OutboundTarget\":\"es\"}");
        var s = new SettingsStore(FilePath).Load();
        Assert.Equal("es", s.OutboundTarget);
        Assert.Equal("fr", s.InboundTarget);
    }

    [Fact]
    public void Languages_All_ExactList()
    {
        Assert.Equal(13, Languages.All.Count);
        Assert.Equal(new LanguageInfo("en", "Anglais", "English"), Languages.All[0]);
        Assert.Equal(new LanguageInfo("pt-BR", "Portugais (Brésil)", "Portuguese (Brazil)"), Languages.All[6]);
        Assert.Equal(new LanguageInfo("tr", "Turc", "Turkish"), Languages.All[12]);
        Assert.All(Languages.All, l => Assert.False(string.IsNullOrWhiteSpace(l.NameEn)));
    }

    [Theory]
    [InlineData("fr", "Allemand")]
    [InlineData("en", "German")]
    [InlineData("xx", "Allemand")]
    public void LanguageInfo_Name_InUiLanguage(string ui, string expected) =>
        Assert.Equal(expected, Languages.All.Single(l => l.Code == "de").Name(ui));

    [Fact]
    public void Settings_UiLanguage_DefaultFrench_RoundTrip()
    {
        Assert.Equal("fr", new AppSettings().UiLanguage);
        var store = new SettingsStore(FilePath);
        store.Save(new AppSettings { UiLanguage = "en" });
        Assert.Equal("en", store.Load().UiLanguage);
    }

    [Theory]
    [InlineData("null", "fr")]
    [InlineData("\"EN\"", "en")]
    [InlineData("\"de\"", "fr")]
    public void Load_UiLanguage_Normalized(string json, string expected)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, "{\"UiLanguage\":" + json + "}");
        Assert.Equal(expected, new SettingsStore(FilePath).Load().UiLanguage);
    }

    [Fact]
    public void Load_LockedFile_ReturnsDefaults_LeavesFileUntouched_BlocksSave()
    {
        var store = new SettingsStore(FilePath);
        store.Save(new AppSettings { EncryptedApiKey = "SECRET" });
        var original = File.ReadAllBytes(FilePath);
        using (new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Equal(new AppSettings(), store.Load());
            Assert.True(store.SaveBlocked);
            Assert.StartsWith("Impossible de lire les paramètres", store.LastLoadError);
            Assert.False(store.Save(new AppSettings()));
        }
        Assert.Equal(original, File.ReadAllBytes(FilePath));
        Assert.False(File.Exists(FilePath + ".bak"));
        Assert.False(File.Exists(FilePath + ".tmp"));
    }

    [Fact]
    public void Load_AfterUnlock_ClearsBlock()
    {
        var store = new SettingsStore(FilePath);
        store.Save(new AppSettings { EncryptedApiKey = "SECRET" });
        using (new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.None)) store.Load();
        Assert.True(store.SaveBlocked);
        Assert.Equal("SECRET", store.Load().EncryptedApiKey);
        Assert.False(store.SaveBlocked);
        Assert.Null(store.LastLoadError);
        Assert.True(store.Save(new AppSettings { OutboundTarget = "de" }));
    }

    [Fact]
    public void Load_Corrupt_BackedUp_SaveAllowed()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, "garbage");
        var store = new SettingsStore(FilePath);
        store.Load();
        Assert.False(store.SaveBlocked);
        Assert.True(store.Save(new AppSettings { OutboundTarget = "de" }));
        Assert.Equal("de", store.Load().OutboundTarget);
    }

    [Fact]
    public void ToString_DoesNotLeakKeyOrGlossary()
    {
        var text = new AppSettings { EncryptedApiKey = "TOPSECRETKEY", Glossary = "mot-prive" }.ToString();
        Assert.DoesNotContain("TOPSECRETKEY", text);
        Assert.DoesNotContain("mot-prive", text);
    }

    [Fact]
    public void Load_NullStringsInJson_NormalizedToDefaults()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, "{\"Glossary\":null,\"OutboundTarget\":null,\"InboundTarget\":null,\"HotkeyMute\":null,\"HotkeyDirect\":null,\"OutboundGate\":null,\"UiLanguage\":null,\"SourceLanguage\":null}");
        var s = new SettingsStore(FilePath).Load();
        Assert.Equal(new AppSettings(), s);
    }

    [Fact]
    public void SourceLanguage_DefaultsToFrench_AndOlderFilesGetTheDefault()
    {
        Assert.Equal("fr", new AppSettings().SourceLanguage);
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, "{\"OutboundTarget\":\"de\"}");
        Assert.Equal("fr", new SettingsStore(FilePath).Load().SourceLanguage);
    }

    [Fact]
    public void CreditsShown_MissingInOlderFiles_IsFalse_AndPersists()
    {
        Assert.False(new AppSettings().CreditsShown);
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, "{\"WizardCompleted\":true}");
        var store = new SettingsStore(FilePath);
        var loaded = store.Load();
        Assert.False(loaded.CreditsShown);
        Assert.True(store.Save(loaded with { CreditsShown = true }));
        Assert.True(new SettingsStore(FilePath).Load().CreditsShown);
    }

    [Fact]
    public void OriginalVoices_RoundTrip()
    {
        var store = new SettingsStore(FilePath);
        var s = new AppSettings { OriginalVoicesVolume = 0.35f, DiscordVolumeRestore = new AppVolumeRestore(
            [new AppVolumeEntry("{casque}", 0.8f, 0.24f), new AppVolumeEntry("{ecran}", 1f, 0.3f)]) };
        Assert.True(store.Save(s));
        Assert.Equal(s, store.Load());
    }

    [Theory]
    [InlineData("1.7", 1f)]
    [InlineData("-0.4", 0f)]
    [InlineData("0.25", 0.25f)]
    public void Load_OriginalVoicesVolume_Clamped(string json, float expected)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, "{\"OriginalVoicesVolume\":" + json + "}");
        Assert.Equal(expected, new SettingsStore(FilePath).Load().OriginalVoicesVolume);
    }

    [Fact]
    public void Load_DiscordVolumeRestore_OutOfRange_Clamped_InvalidEntriesDropped()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, "{\"DiscordVolumeRestore\":{\"Entries\":[{\"Device\":\"d\",\"Original\":3,\"Applied\":-1},{\"Device\":null,\"Original\":1,\"Applied\":0.5},null]}}");
        Assert.Equal(new AppVolumeRestore([new AppVolumeEntry("d", 1f, 0f)]), new SettingsStore(FilePath).Load().DiscordVolumeRestore);
    }

    [Theory]
    [InlineData("{\"DiscordVolumeRestore\":{\"Entries\":[]}}")]
    [InlineData("{\"DiscordVolumeRestore\":{\"Entries\":null}}")]
    [InlineData("{\"DiscordVolumeRestore\":{}}")]
    public void Load_DiscordVolumeRestore_WithoutEntries_IsNull(string json)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, json);
        Assert.Null(new SettingsStore(FilePath).Load().DiscordVolumeRestore);
    }

    [Fact]
    public void AppVolumeRestore_HasValueEquality()
    {
        var a = new AppVolumeRestore([new AppVolumeEntry("d", 1f, 0.5f)]);
        var b = new AppVolumeRestore(new List<AppVolumeEntry> { new("d", 1f, 0.5f) });
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.NotEqual(a, new AppVolumeRestore([new AppVolumeEntry("d", 1f, 0.4f)]));
    }
}
