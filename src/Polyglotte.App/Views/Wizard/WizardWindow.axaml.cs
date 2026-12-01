using Polyglotte.Core;
using Avalonia.Controls;
using Polyglotte.App.Localization;
using Polyglotte.App.Logging;
using Polyglotte.App.ViewModels;

namespace Polyglotte.App.Views.Wizard;

/// <summary>Fenêtre de l'assistant. À sa fermeture (terminé ou non), micro, casque et essai sont libérés.</summary>
public partial class WizardWindow : Window
{
    private readonly WizardViewModel _vm = null!;
    private bool _released;
    private bool _releasing;

    /// <summary>Requis par le chargeur XAML ; l'appli utilise le constructeur avec ViewModel.</summary>
    public WizardWindow() => InitializeComponent();

    public WizardWindow(WizardViewModel vm)
    {
        InitializeComponent();
        DataContext = _vm = vm;
        vm.Finished += OnFinished;
        Opened += (_, _) => KeyEditor.FocusKey();
    }

    /// <summary>Vrai si l'utilisateur est allé jusqu'à « Terminer ».</summary>
    public bool Completed { get; private set; }

    /// <summary>Clé retenue par l'assistant (valable si <see cref="Completed"/>).</summary>
    public string? FinalApiKey => _vm?.FinalApiKey;

    private async void OnFinished(bool saved)
    {
        Completed = true;
        try
        {
            if (!saved)
                await MessageWindow.ShowAsync(this, Loc.Get("Main.Title"), Loc.Format("Wizard.SaveFailed", Log.Directory), MessageKind.Warning);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Assistant : message d'enregistrement impossible");
        }
        Close();
    }

    // Fermeture : on annule la première demande, on libère micro, casque et session d'essai sans bloquer
    // l'interface, puis on referme pour de bon (un seul passage grâce aux drapeaux).
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (_released || _vm is null)
        {
            base.OnClosing(e);
            return;
        }
        e.Cancel = true;
        if (_releasing) return;
        _releasing = true;
        ReleaseThenCloseAsync().Forget(ex => Log.Error(ex, "Fermeture de l'assistant en échec"));
    }

    private async Task ReleaseThenCloseAsync()
    {
        IsEnabled = false;
        _vm.Finished -= OnFinished;
        try
        {
            await _vm.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Assistant : libération incomplète");
        }
        _released = true;
        Close();
    }
}
