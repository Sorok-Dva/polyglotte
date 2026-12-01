using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Polyglotte.App.ViewModels;

namespace Polyglotte.App.Views;

public partial class TranslationWindow : Window
{
    private const double CompactWidth = 440;

    private readonly TranslationViewModel _vm;
    // Défilement automatique tant que l'utilisateur est en bas de la liste.
    private bool _followTail = true;
    private Size _normalSize;
    private PixelPoint _normalPosition;

    /// <summary>Requis par le chargeur XAML ; l'appli utilise le constructeur avec ViewModel.</summary>
    public TranslationWindow() : this(null!) { }

    public TranslationWindow(TranslationViewModel vm)
    {
        InitializeComponent();
        DataContext = _vm = vm;
        if (vm is null) return;
        vm.ClipboardWriter = WriteClipboardAsync;
        vm.PropertyChanged += OnViewModelChanged;
        vm.Items.CollectionChanged += OnItemsChanged;
        Scroller.ScrollChanged += OnScrollChanged;
        Opened += (_, _) =>
        {
            Scroller.ScrollToEnd();
            if (vm.IsCompact) ApplyCompact(true);
        };
        Closed += (_, _) =>
        {
            vm.PropertyChanged -= OnViewModelChanged;
            vm.Items.CollectionChanged -= OnItemsChanged;
            if (vm.ClipboardWriter == WriteClipboardAsync) vm.ClipboardWriter = null;
            vm.IsCompact = false; // la fenêtre rouvre toujours en mode normal
        };
    }

    private Task WriteClipboardAsync(string text) =>
        Clipboard?.SetTextAsync(text) ?? throw new InvalidOperationException("Presse-papiers indisponible.");

    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_followTail) Avalonia.Threading.Dispatcher.UIThread.Post(Scroller.ScrollToEnd, Avalonia.Threading.DispatcherPriority.Background);
    }

    private void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (e.ExtentDelta.Y == 0)
        {
            // Défilement par l'utilisateur (ou redimensionnement) : on suit seulement s'il est revenu en bas.
            _followTail = Scroller.Offset.Y >= Scroller.Extent.Height - Scroller.Viewport.Height - 2;
            return;
        }
        if (_followTail) Scroller.ScrollToEnd();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TranslationViewModel.IsCompact)) ApplyCompact(_vm.IsCompact);
    }

    // Compact : sans bordure ni barre de titre, fond transparent (la superposition dessine son propre fond
    // semi-transparent arrondi), hauteur ajustée au contenu. Retour : taille et position d'avant.
    private void ApplyCompact(bool compact)
    {
        if (compact)
        {
            _normalSize = ClientSize;
            _normalPosition = Position;
            TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
            Background = Brushes.Transparent;
            SystemDecorations = SystemDecorations.None;
            MinHeight = 0;
            Width = CompactWidth;
            SizeToContent = SizeToContent.Height;
        }
        else
        {
            SizeToContent = SizeToContent.Manual;
            SystemDecorations = SystemDecorations.Full;
            ClearValue(BackgroundProperty);
            TransparencyLevelHint = [WindowTransparencyLevel.None];
            MinHeight = 120;
            if (_normalSize.Width > 0)
            {
                Width = _normalSize.Width;
                Height = _normalSize.Height;
                Position = _normalPosition;
            }
            _followTail = true;
            Scroller.ScrollToEnd();
        }
    }

    private void Overlay_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.ClickCount >= 2)
        {
            _vm.IsCompact = false;
            e.Handled = true;
            return;
        }
        BeginMoveDrag(e);
    }

    private void Overlay_DoubleTapped(object? sender, TappedEventArgs e) => _vm.IsCompact = false;
}
