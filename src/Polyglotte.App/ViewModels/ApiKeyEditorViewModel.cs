using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Polyglotte.App.Localization;
using Polyglotte.App.Logging;
using Polyglotte.Core.Config;
using Polyglotte.Core.Gemini;
using Polyglotte.Core.Setup;

namespace Polyglotte.App.ViewModels;

/// <summary>
/// Saisie et test d'une clé API Gemini (assistant et changement de clé). Le test ouvre une vraie session sortante,
/// attend <c>SetupComplete</c> et la ferme. La clé n'est jamais journalisée. Thread de l'interface.
/// </summary>
public sealed partial class ApiKeyEditorViewModel : ObservableObject, IDisposable
{
    private readonly Func<AppSettings> _settings;
    private readonly string? _existingKey;
    private CancellationTokenSource? _testCts;
    // Incrémenté à chaque modification de la saisie : un résultat obtenu pour une saisie antérieure est ignoré.
    private int _keyVersion;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasKey))]
    [NotifyCanExecuteChangedFor(nameof(TestCommand))]
    private string _key = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResultText), nameof(IsOk), nameof(IsRefused))]
    private KeyTestResult? _result;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResultText))]
    [NotifyCanExecuteChangedFor(nameof(TestCommand))]
    private bool _isTesting;

    /// <param name="existingKey">Clé déjà enregistrée, gardée si rien n'est saisi (null : aucune).</param>
    public ApiKeyEditorViewModel(Func<AppSettings> settings, string? existingKey)
    {
        _settings = settings;
        _existingKey = string.IsNullOrWhiteSpace(existingKey) ? null : existingKey;
        Loc.LanguageChanged += OnLanguageChanged;
    }

    /// <summary>Clé saisie, sinon la clé déjà enregistrée ; null s'il n'y en a aucune.</summary>
    public string? EffectiveKey => Key.Trim() is { Length: > 0 } typed ? typed : _existingKey;

    /// <summary>Vrai si une nouvelle clé a été saisie (à chiffrer et enregistrer).</summary>
    public bool IsNewKey => Key.Trim().Length > 0;

    public bool HasExistingKey => _existingKey is not null;

    public bool HasKey => EffectiveKey is not null;

    public bool IsOk => Result == KeyTestResult.Ok;

    public bool IsRefused => Result == KeyTestResult.Refused;

    public string ResultText =>
        IsTesting ? Loc.Get("ApiKey.Testing")
        : Result switch
        {
            KeyTestResult.Ok => Loc.Get("ApiKey.Result.Ok"),
            KeyTestResult.Refused => Loc.Get("ApiKey.Result.Refused"),
            KeyTestResult.Unreachable => Loc.Get("ApiKey.Result.Unreachable"),
            _ => "",
        };

    partial void OnKeyChanged(string value)
    {
        _keyVersion++;
        CancelTest();
        Result = null;
    }

    private bool CanTest() => HasKey && !IsTesting;

    [RelayCommand(CanExecute = nameof(CanTest))]
    private async Task TestAsync()
    {
        if (EffectiveKey is not { } key) return;
        CancelTest();
        var version = _keyVersion;
        var cts = _testCts = new CancellationTokenSource();
        IsTesting = true;
        Result = null;
        try
        {
            var settings = _settings();
            var setup = Engine.LaneOptionsFor(settings, settings.OutboundTarget, echo: true).Setup;
            var result = await ApiKeyProbe.TestAsync(
                () => new GeminiLiveSession(() => new ClientWebSocketTransport(), key, TimeProvider.System), setup, cts.Token);
            Log.Info("Test de la clé API : {Result}", result);
            // Saisie modifiée pendant le test (la sonde a pu aboutir malgré l'annulation) : résultat périmé.
            if (version == _keyVersion && !cts.IsCancellationRequested) Result = result;
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            // Saisie modifiée ou fenêtre fermée pendant le test.
        }
        finally
        {
            if (ReferenceEquals(_testCts, cts))
            {
                _testCts = null;
                IsTesting = false;
            }
            cts.Dispose();
        }
    }

    private void CancelTest()
    {
        try { _testCts?.Cancel(); } catch (ObjectDisposedException) { }
    }

    private void OnLanguageChanged() => OnPropertyChanged(nameof(ResultText));

    public void Dispose()
    {
        Loc.LanguageChanged -= OnLanguageChanged;
        CancelTest();
    }
}
