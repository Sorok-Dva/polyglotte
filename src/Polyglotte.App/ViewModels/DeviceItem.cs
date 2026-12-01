using Polyglotte.App.Localization;
using Polyglotte.Core.Platform;

namespace Polyglotte.App.ViewModels;

/// <summary>Périphérique d'une liste des paramètres ; libellé « Nom (absent) » s'il a disparu entre-temps.</summary>
public sealed record DeviceItem(DeviceOption Option)
{
    public string Id => Option.Id;

    public string Label => Option.Missing ? Loc.Format("Settings.DeviceMissing", Option.Name) : Option.Name;
}
