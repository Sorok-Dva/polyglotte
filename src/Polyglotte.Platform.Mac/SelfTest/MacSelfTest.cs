using System.Text;
using System.Text.Json;
using NAudio.Wave;
using Polyglotte.Core.Audio;
using Polyglotte.Core.Modes;
using Polyglotte.Core.Platform;
using Polyglotte.Platform.Mac.Audio;
using Polyglotte.Platform.Mac.Native;
using Cue = Polyglotte.Core.Modes.Cue;

namespace Polyglotte.Platform.Mac.SelfTest;

/// <summary>
/// Autotest manuel de la couche audio macOS (<c>--selftest</c>), mêmes 5 étapes que sous Windows. Code de sortie 0 si
/// tout passe. <c>--devices-only</c> : seulement l'étape 1 (liste et détection, sans aucun son, micro ni capture :
/// sans danger par ssh). La première exécution depuis le Terminal déclenche les demandes d'autorisation de macOS
/// (micro, puis capture audio) au nom du Terminal.
/// </summary>
public static class MacSelfTest
{
    private static int _failures;

    public static int RunFromCommandLine(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        var devicesOnly = args.Contains("--devices-only", StringComparer.OrdinalIgnoreCase);
        var code = Task.Run(() => RunAsync(devicesOnly)).GetAwaiter().GetResult();
        Console.Out.Flush();
        return code;
    }

    public static async Task<int> RunAsync(bool devicesOnly)
    {
        _failures = 0;
        MacDiagnostics.Warning += m => Console.WriteLine($"        (diagnostic) {m}");
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Console.WriteLine($"  ÉCHEC Exception non gérée : {e.ExceptionObject}");
            Console.Out.Flush();
        };
        Console.WriteLine(devicesOnly ? "=== Polyglotte : autotest macOS (périphériques seulement) ===" : "=== Polyglotte : autotest audio macOS ===");
        try
        {
            try
            {
                PaLibrary.EnsureLoaded();
                Pass($"{PaNative.FileName} chargée (ABI {PaNative.ExpectedAbiVersion}) : {PaLibrary.LoadedFrom ?? "recherche par défaut"}");
            }
            catch (PlatformLibraryException e)
            {
                Fail(e.Message);
                return Finish();
            }

            using var catalog = new MacDeviceCatalog();
            var picks = StepDevices();
            if (!devicesOnly)
            {
                await StepCues(catalog, picks.Headset);
                await StepMic(picks.Mic);
                await StepDiscord();
                await StepDirect(picks.Mic, picks.Cable);
            }
        }
        catch (Exception e)
        {
            Fail($"Exception inattendue : {e}");
        }
        return Finish();
    }

    private static int Finish()
    {
        Console.WriteLine();
        Console.WriteLine(_failures == 0
            ? "=== RÉSULTAT : tous les contrôles automatiques sont passés (PASS) ==="
            : $"=== RÉSULTAT : {_failures} contrôle(s) en ÉCHEC ===");
        return _failures == 0 ? 0 : 1;
    }

    private static void Pass(string msg) => Console.WriteLine($"  PASS  {msg}");
    private static void Fail(string msg) { _failures++; Console.WriteLine($"  ÉCHEC {msg}"); }
    private static void Info(string msg) => Console.WriteLine($"        {msg}");
    private static string Db(double db) => double.IsNegativeInfinity(db) ? "-inf dBFS" : $"{db:F1} dBFS";

    private static string Permission(int status) => status switch
    {
        PaNative.PermissionAuthorized => "accordée",
        PaNative.PermissionDenied => "refusée",
        _ => "pas encore décidée (macOS demandera)",
    };

    /// <summary>Le périphérique par défaut s'il est permis, sinon le premier autre de ce sens qui l'est.</summary>
    private static AudioDeviceInfo? DefaultAllowed(
        AudioDeviceInfo? fallbackDefault, IEnumerable<AudioDeviceInfo> pool, Func<AudioDeviceInfo, bool> allowed) =>
        fallbackDefault is not null && allowed(fallbackDefault) ? fallbackDefault : pool.FirstOrDefault(allowed);

    private static bool NotCable(AudioDeviceInfo d) => !DeviceResolver.IsVirtualCable(d);

    // 1. Périphériques ---------------------------------------------------------------------------
    private static (AudioDeviceInfo? Cable, AudioDeviceInfo? Headset, AudioDeviceInfo? Mic) StepDevices()
    {
        Console.WriteLine();
        Console.WriteLine("[1/5] Périphériques audio actifs");
        var list = MacDeviceCatalog.Snapshot();
        foreach (var d in list.Devices)
        {
            var isDefault = d == (d.IsCapture ? list.DefaultInput : list.DefaultOutput) ? "  (par défaut)" : "";
            var aggregate = !d.IsAggregate ? ""
                : DeviceResolver.IsVirtualCable(d)
                    ? $"  agrégat de : {string.Join(", ", d.SubDeviceNames)} → contient le câble : jamais casque, micro ni sons"
                    : !DeviceResolver.IsSafeForSounds(d)
                        ? $"  agrégat de : {(d.SubDeviceNames.Count == 0 ? "(inconnu)" : string.Join(", ", d.SubDeviceNames))} → contenu inconnu : jamais casque ni sons"
                        : $"  agrégat de : {string.Join(", ", d.SubDeviceNames)}";
            Info($"{(d.IsCapture ? "ENTRÉE" : "SORTIE")}  {d.Name}{isDefault}  [{d.Id}]{aggregate}");
        }

        var cable = DeviceResolver.FindCableInput(list.Devices);
        if (cable is not null) Pass($"Câble virtuel trouvé : {cable.Name}");
        else Fail("BlackHole 2ch introuvable (brew install blackhole-2ch, ou existential.audio/blackhole, puis redémarrer le Mac).");

        var headset = DefaultAllowed(list.DefaultOutput, list.Devices.Where(d => !d.IsCapture), DeviceResolver.IsSafeForSounds);
        if (headset is not null) Pass($"Casque (sortie par défaut hors câble) : {headset.Name}");
        else Fail("Aucune sortie hors câble virtuel.");

        var mic = DefaultAllowed(list.DefaultInput, list.Devices.Where(d => d.IsCapture), NotCable);
        if (mic is not null) Pass($"Micro (entrée par défaut hors câble) : {mic.Name}");
        else Fail("Aucune entrée hors câble virtuel.");

        var defaults = Core.Setup.DefaultDeviceCheck.Evaluate([list.DefaultOutput], [list.DefaultInput]);
        if (defaults.OutputIsCable) Console.WriteLine("  ATTENTION : la sortie par défaut de macOS est le câble virtuel (tu n'entends plus rien).");
        if (defaults.InputIsCable) Console.WriteLine("  ATTENTION : l'entrée par défaut de macOS est le câble virtuel.");

        Info($"Autorisation du micro : {Permission(MicPermission.Status())}");
        Info($"Autorisation de capture audio : {Permission(PaNative.TapPermissionStatus())}");
        Info(DiscordProcesses());
        return (cable, headset, mic);
    }

    /// <summary>Diagnostic du tap (ne crée rien) : processus audio de Discord visibles.</summary>
    private static string DiscordProcesses()
    {
        try
        {
            using var doc = JsonDocument.Parse(PaNative.TapDryRunJson(MacDiscordCapture.BundlePrefix) ?? "{}");
            var count = doc.RootElement.TryGetProperty("matchedObjectIDs", out var ids) && ids.ValueKind == JsonValueKind.Array
                ? ids.GetArrayLength() : 0;
            return count > 0
                ? $"Discord : {count} processus audio trouvés (capturables par le tap)"
                : "Discord : aucun processus audio trouvé (Discord est-il lancé ?)";
        }
        catch (Exception e)
        {
            return $"Discord : diagnostic du tap illisible ({e.Message})";
        }
    }

    // 2. Sons -------------------------------------------------------------------------------------
    private static async Task StepCues(MacDeviceCatalog catalog, AudioDeviceInfo? headset)
    {
        Console.WriteLine();
        Console.WriteLine("[2/5] Les 6 sons dans le casque (écoute : ils doivent tous être différents)");
        if (headset is null) { Fail("Aucun casque : étape impossible."); return; }
        Info($"Casque : {headset.Name}");

        using var player = new MacCuePlayer(() => headset.Id, catalog);
        var played = 0;
        foreach (var cue in Enum.GetValues<Cue>())
        {
            Console.WriteLine($"  Son : {cue}");
            player.Play(cue);
            if (player.LastError is { } error) { Fail($"Lecture de {cue} impossible : {error.Message}"); continue; }
            played++;
            var seconds = CueSynth.Render(cue, AudioConstants.BusSampleRate).Length / (double)AudioConstants.BusSampleRate;
            await Task.Delay(TimeSpan.FromSeconds(seconds + 0.6));
        }
        if (played == 6) Pass("6 sons lancés sans erreur (à confirmer à l'oreille)");
    }

    // 3. Micro -----------------------------------------------------------------------------------
    private static async Task StepMic(AudioDeviceInfo? micInfo)
    {
        Console.WriteLine();
        Console.WriteLine("[3/5] Niveau du micro");
        if (OpenMic(micInfo) is not { } capture) return;

        using (capture)
        {
            var frames = 0;
            var max = double.NegativeInfinity;
            string? lost = null;
            var busBytes = 0L;
            capture.Level += db => { Interlocked.Increment(ref frames); if (db > max) max = db; };
            capture.Lost += r => lost = r;
            capture.Bus48k += b => Interlocked.Add(ref busBytes, b.Length);
            try { capture.Start(); }
            catch (Exception e) { Fail($"Démarrage du micro impossible : {e.Message}"); return; }

            Console.WriteLine("  Parle dans le micro pendant 3 s…");
            for (var i = 1; i <= 3; i++)
            {
                await Task.Delay(1000);
                Info($"t={i} s  trames={frames}  niveau max={Db(max)}");
            }

            if (lost is not null) Fail(lost);
            if (frames >= 25) Pass($"{frames} trames de 100 ms reçues (attendu ≈ 30)");
            else Fail($"seulement {frames} trames reçues en 3 s");
            if (busBytes >= 48000 * 2 * 2) Pass($"bus 48 kHz : {busBytes} octets");
            else Fail($"bus 48 kHz : {busBytes} octets (attendu ≈ 288000)");
            if (max > -50) Pass($"niveau max {Db(max)} : le micro capte ta voix");
            else Fail($"niveau max {Db(max)} : micro muet ou trop faible (as-tu parlé ? autorisation accordée ?)");
        }
    }

    /// <summary>Micro choisi, après la demande d'autorisation de macOS ; null (avec ÉCHEC) sinon.</summary>
    private static MacMicCapture? OpenMic(AudioDeviceInfo? micInfo)
    {
        if (micInfo is null) { Fail("Aucun micro : étape impossible."); return null; }
        Info($"Micro : {micInfo.Name}");
        try
        {
            if (MicPermission.Status() == PaNative.PermissionUnknown)
                Console.WriteLine("  macOS va demander l'accès au micro : réponds « Autoriser » (60 s).");
            MicPermission.Ensure();
            Pass("autorisation du micro accordée");
        }
        catch (AudioPermissionDeniedException e)
        {
            Fail($"{e.Message} Pour le Terminal : Réglages Système › Confidentialité et sécurité › Micro › Terminal.");
            return null;
        }
        return new MacMicCapture(micInfo.Id);
    }

    // 4. Discord ----------------------------------------------------------------------------------
    private static async Task StepDiscord()
    {
        Console.WriteLine();
        Console.WriteLine("[4/5] Capture de Discord (le niveau doit bouger quand quelqu'un parle, rester à plat si seul le jeu fait du bruit)");
        using var capture = new MacDiscordCapture();
        var frames = 0;
        var last = double.NegativeInfinity;
        capture.Level += db => { Interlocked.Increment(ref frames); last = db; };
        capture.AttachedChanged += a => Info(a ? "(événement) attaché à Discord" : "(événement) détaché de Discord");
        capture.Start();

        var attached = false;
        for (var i = 0; i < 50 && !attached; i++)
        {
            attached = capture.Attached;
            if (!attached) await Task.Delay(100);
        }
        Info($"état d'ouverture du tap : {TapStatus(capture.LastOpenStatus)}");
        if (capture.ProblemKey == PlatformProblemKeys.AppAudioPermissionDenied)
        {
            Fail("Autorisation de capture audio refusée — Réglages Système › Confidentialité et sécurité › Enregistrement de l'écran et de l'audio du système › Terminal.");
            return;
        }
        if (!attached)
        {
            Fail($"Discord non attaché après 5 s{(capture.LastMessage is null ? " (Discord est-il lancé ?)" : " : " + capture.LastMessage)}");
            return;
        }
        Pass("attaché aux processus de Discord");

        Console.WriteLine("  Écoute 5 s (fais parler quelqu'un sur Discord)…");
        for (var i = 1; i <= 5; i++)
        {
            await Task.Delay(1000);
            Info($"t={i} s  trames reçues={frames}  dernier niveau={Db(last)}");
        }
        if (capture.ProblemKey == PlatformProblemKeys.AppAudioPermissionDenied)
            Fail("Autorisation de capture audio refusée pendant l'écoute (réponse « Ne pas autoriser » ?).");
        else if (!capture.Attached) Fail("détaché de Discord pendant l'écoute");
        else Pass(frames > 0 ? $"{frames} trames reçues de Discord" : "attaché, aucune trame (le tap n'a rien livré)");
    }

    private static string TapStatus(int status) => status switch
    {
        PaNative.TapOk => "OK (attaché)",
        PaNative.TapNoProcess => "en attente d'un processus Discord",
        PaNative.TapPermissionDenied => "autorisation refusée",
        PaNative.TapUnsupportedOs => "macOS trop ancien (14.2 requis)",
        PaNative.TapError => "erreur",
        _ => "inconnu (ouverture en cours ?)",
    };

    // 5. Direct -----------------------------------------------------------------------------------
    private static async Task StepDirect(AudioDeviceInfo? micInfo, AudioDeviceInfo? cableInfo)
    {
        Console.WriteLine();
        Console.WriteLine("[5/5] Direct : 2 s de micro envoyées vers BlackHole 2ch");
        if (cableInfo is null) { Fail("BlackHole introuvable : étape impossible."); return; }
        if (OpenMic(micInfo) is not { } mic) return;

        using (mic)
        {
            var buffer = new LatencyCappedWaveProvider(new WaveFormat(AudioConstants.BusSampleRate, 16, 1), TimeSpan.FromSeconds(0.2));
            string? lost = null;
            var sent = 0L;
            mic.Bus48k += b => { buffer.AddSamples(b, 0, b.Length); Interlocked.Add(ref sent, b.Length); };
            mic.Lost += r => lost = r;
            using (var output = new MacRenderOutput(cableInfo.Id, buffer, 1f))
            {
                output.Lost += r => lost = r;
                try { mic.Start(); output.Start(); }
                catch (Exception e) { Fail($"Démarrage impossible : {e.Message}"); return; }

                Console.WriteLine("  Parle maintenant : regarde l'indicateur vocal dans Discord (micro Discord = « BlackHole 2ch »).");
                await Task.Delay(2000);
            }
            if (lost is not null) Fail(lost);
            else if (sent >= 48000 * 2 * 1.5) Pass($"{sent} octets de micro envoyés vers {cableInfo.Name} sans erreur (indicateur Discord à confirmer à l'œil)");
            else Fail($"seulement {sent} octets envoyés en 2 s");
        }
    }
}
