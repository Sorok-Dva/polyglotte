using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Polyglotte.App.Localization;
using Polyglotte.App.Logging;
using Polyglotte.Core.Config;
using Polyglotte.Core.Setup;

namespace Polyglotte.App.ViewModels;

/// <summary>
/// Changement de la clé API. La clé enregistrée (qui fonctionne) n'est remplacée qu'après un test réussi ; « OK » lance
/// le test s'il n'a pas été fait. Gemini injoignable : « Enregistrer quand même » doit être confirmé ; clé refusée :
/// jamais (<see cref="KeyReplacement"/>). Thread de l'interface ; <see cref="Dispose"/> à la fermeture.
/// </summary>
public sealed partial class ApiKeyDialogViewModel : ObservableObject, IDisposable
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ErrorText))]
    private LocalizedText? _error;

    public ApiKeyDialogViewModel(Func<AppSettings> settings)
    {
        Editor = new ApiKeyEditorViewModel(settings, existingKey: null);
        Editor.PropertyChanged += OnEditorChanged;
        Loc.LanguageChanged += OnLanguageChanged;
    }

    public ApiKeyEditorViewModel Editor { get; }

    public string? ErrorText => Error?.ToString();

    /// <summary>Gemini était injoignable lors du test : l'enregistrement peut être confirmé explicitement.</summary>
    public bool CanSaveAnyway => !Editor.IsTesting && Editor.Result == KeyTestResult.Unreachable;

    /// <summary>Clé acceptée (testée, ou confirmée malgré Gemini injoignable) : à chiffrer et enregistrer.</summary>
    public event Action<string>? Accepted;

    [RelayCommand]
    private async Task ConfirmAsync()
    {
        var decision = Decide(confirmed: false);
        if (decision == KeyReplacementDecision.Test)
        {
            await Editor.TestCommand.ExecuteAsync(null);
            decision = Decide(confirmed: false);
        }
        Apply(decision);
    }

    [RelayCommand]
    private void SaveAnyway()
    {
        var decision = Decide(confirmed: true);
        if (decision == KeyReplacementDecision.Accept) Log.Warn("Clé API enregistrée sans vérification : Gemini injoignable");
        Apply(decision);
    }

    private KeyReplacementDecision Decide(bool confirmed) =>
        KeyReplacement.Decide(Editor.EffectiveKey is not null, Editor.IsTesting, Editor.Result, confirmed);

    private void Apply(KeyReplacementDecision decision)
    {
        Error = decision switch
        {
            KeyReplacementDecision.Empty => new LocalizedText("ApiKey.Empty"),
            KeyReplacementDecision.Wait => new LocalizedText("ApiKey.WaitTest"),
            KeyReplacementDecision.Test => new LocalizedText("ApiKey.TestFirst"),
            KeyReplacementDecision.Refused => new LocalizedText("ApiKey.Result.Refused"),
            KeyReplacementDecision.ConfirmUnreachable => new LocalizedText("ApiKey.ConfirmUnreachable"),
            _ => null,
        };
        if (decision == KeyReplacementDecision.Accept && Editor.EffectiveKey is { } key) Accepted?.Invoke(key);
    }

    private void OnEditorChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ApiKeyEditorViewModel.Key)) Error = null;
        if (e.PropertyName is nameof(ApiKeyEditorViewModel.Result) or nameof(ApiKeyEditorViewModel.IsTesting))
            OnPropertyChanged(nameof(CanSaveAnyway));
    }

    private void OnLanguageChanged() => OnPropertyChanged(nameof(ErrorText));

    public void Dispose()
    {
        Editor.PropertyChanged -= OnEditorChanged;
        Loc.LanguageChanged -= OnLanguageChanged;
        Editor.Dispose();
    }
}
