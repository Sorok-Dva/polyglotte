using NAudio.CoreAudioApi;
using NAudio.Wave;
using Polyglotte.Core.Audio;
using Polyglotte.Core.Config;
using Polyglotte.Core.Modes;
using Polyglotte.Core.Platform;
using Polyglotte.Platform.Windows.Audio;
using Cue = Polyglotte.Core.Modes.Cue;

namespace Polyglotte.Platform.Windows.SelfTest;

/// <summary>Autotest manuel de la couche audio Windows (lancé avec --selftest). Code de sortie 0 si tout passe.</summary>
public static class WindowsSelfTest
{
    private static int _failures;

    /// <summary>Point d'entrée de <c>--selftest</c> : console du terminal, autotest, code de sortie (0 = tout passe).</summary>
    public static int RunFromCommandLine()
    {
        ConsoleOutput.Attach();
        // Thread MTA du pool : les appels COM audio n'ont pas besoin du thread STA de l'interface.
        var code = Task.Run(RunAsync).GetAwaiter().GetResult();
        Console.Out.Flush();
        return code;
    }

    public static async Task<int> RunAsync()
    {
        _failures = 0;
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Console.WriteLine($"  ÉCHEC Exception non gérée : {e.ExceptionObject}");
            Console.Out.Flush();
        };
        Console.WriteLine("=== Polyglotte : autotest audio ===");
        try
        {
            using var catalog = new WindowsDeviceCatalog();
            var devices = catalog.List();
            var saved = LoadSavedSettings();
            var (cable, headsetInfo, micInfo) = StepDevices(devices, saved);

            await StepCues(catalog, headsetInfo);
            await StepMic(catalog, micInfo);
            await StepDiscord();
            await StepDirect(catalog, micInfo, cable);
        }
        catch (Exception e)
        {
            Fail($"Exception inattendue : {e}");
        }

        Console.WriteLine();
        Console.WriteLine(_failures == 0
            ? "=== RÉSULTAT : tous les contrôles automatiques sont passés (PASS) ==="
            : $"=== RÉSULTAT : {_failures} contrôle(s) en ÉCHEC ===");
        return _failures == 0 ? 0 : 1;
    }

    /// <summary>Périphérique par défaut de Windows, sauf s'il s'agit du câble virtuel (alors le premier autre actif).</summary>
    private static MMDevice DefaultNonCable(DataFlow flow, Role role)
    {
        using var enumerator = new MMDeviceEnumerator();
        var def = enumerator.GetDefaultAudioEndpoint(flow, role);
        if (!DeviceResolver.IsVirtualCable(def.FriendlyName)) return def;
        def.Dispose();
        foreach (var d in enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active))
        {
            if (!DeviceResolver.IsVirtualCable(d.FriendlyName)) return d;
            d.Dispose();
        }
        throw new InvalidOperationException("Aucun périphérique hors câble virtuel disponible.");
    }

    private static void Pass(string msg) => Console.WriteLine($"  PASS  {msg}");
    private static void Fail(string msg) { _failures++; Console.WriteLine($"  ÉCHEC {msg}"); }
    private static void Info(string msg) => Console.WriteLine($"        {msg}");
    private static string Db(double db) => double.IsNegativeInfinity(db) ? "-inf dBFS" : $"{db:F1} dBFS";

    // 1. Périphériques ---------------------------------------------------------------------------
    /// <summary>Paramètres enregistrés par l'appli (choix du micro et du casque), sinon les défauts. Ne lève jamais.</summary>
    private static AppSettings LoadSavedSettings() =>
        new SettingsStore(Path.Combine(WindowsPlatformServices.DefaultSettingsDirectory, "settings.json")).Load();

    /// <summary>
    /// Choix enregistré (identifiant, puis nom), sinon <see cref="AppSettings.PreferredDeviceHint"/>. Null si rien n'est
    /// enregistré ni désigné : les étapes suivantes prennent alors le périphérique par défaut de Windows (hors câble).
    /// </summary>
    private static AudioDeviceInfo? Chosen(
        string? id, string? name, bool isCapture, IReadOnlyList<AudioDeviceInfo> devices, string role, string? hint)
    {
        if (id is not null || name is not null)
        {
            var d = DeviceResolver.Resolve(id, name, isCapture, devices);
            if (d is not null && !DeviceResolver.IsVirtualCable(d)) Pass($"{role} enregistré trouvé : {d.Name}");
            else Fail($"{role} enregistré ({name ?? id}) introuvable.");
            return d is not null && !DeviceResolver.IsVirtualCable(d) ? d : null;
        }
        var preferred = isCapture ? DeviceResolver.FindPreferredMic(devices, hint) : DeviceResolver.FindPreferredHeadset(devices, hint);
        if (preferred is not null && !DeviceResolver.IsVirtualCable(preferred))
        {
            Pass($"{role} désigné par PreferredDeviceHint trouvé : {preferred.Name}");
            return preferred;
        }
        Info($"{role} : aucun choix enregistré (lance l'assistant), périphérique par défaut de Windows.");
        return null;
    }

    private static (AudioDeviceInfo? Cable, AudioDeviceInfo? Headset, AudioDeviceInfo? Mic) StepDevices(
        IReadOnlyList<AudioDeviceInfo> devices, AppSettings saved)
    {
        Console.WriteLine();
        Console.WriteLine("[1/5] Périphériques audio actifs");
        foreach (var d in devices) Info($"{(d.IsCapture ? "ENTRÉE" : "SORTIE")}  {d.Name}");

        var cable = DeviceResolver.FindCableInput(devices);
        if (cable is not null) Pass($"CABLE Input trouvé : {cable.Name}");
        else Fail("CABLE Input (VB-Audio Virtual Cable) introuvable.");

        var headset = Chosen(saved.HeadsetDeviceId, saved.HeadsetDeviceName, false, devices, "Casque", saved.PreferredDeviceHint);
        var mic = Chosen(saved.MicDeviceId, saved.MicDeviceName, true, devices, "Micro", saved.PreferredDeviceHint);
        return (cable, headset, mic);
    }

    // 2. Sons -------------------------------------------------------------------------------------
    private static async Task StepCues(WindowsDeviceCatalog catalog, AudioDeviceInfo? headsetInfo)
    {
        Console.WriteLine();
        Console.WriteLine("[2/5] Les 6 sons dans le casque (écoute : ils doivent tous être différents)");
        if (headsetInfo is null)
            Console.WriteLine("  ATTENTION : pas de casque choisi, repli sur la sortie par défaut de Windows.");

        using var player = new CuePlayer(() =>
        {
            if (headsetInfo is not null && catalog.Open(headsetInfo.Id) is { } d) return d;
            return DefaultNonCable(DataFlow.Render, Role.Multimedia);
        });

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

    // 3. Micro -------------------------------------------------------------------
    private static async Task StepMic(WindowsDeviceCatalog catalog, AudioDeviceInfo? micInfo)
    {
        Console.WriteLine();
        Console.WriteLine("[3/5] Niveau du micro");
        var mic = OpenMic(catalog, micInfo);
        if (mic is null) return;

        using (mic)
        using (var capture = new MicCapture(mic))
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
            else Fail($"niveau max {Db(max)} : micro muet ou trop faible (as-tu parlé ?)");

        }
    }

    private static MMDevice? OpenMic(WindowsDeviceCatalog catalog, AudioDeviceInfo? micInfo)
    {
        var mic = micInfo is null ? null : catalog.Open(micInfo.Id);
        if (mic is not null) return mic;
        Console.WriteLine("  ATTENTION : pas de micro choisi, repli sur le micro par défaut de Windows.");
        try { return DefaultNonCable(DataFlow.Capture, Role.Communications); }
        catch (Exception e) { Fail($"Aucun micro disponible : {e.Message}"); return null; }
    }

    // 4. Discord ----------------------------------------------------------------------------------
    private static async Task StepDiscord()
    {
        Console.WriteLine();
        Console.WriteLine("[4/5] Capture de Discord (le niveau doit bouger quand quelqu'un parle, rester à plat si seul le jeu fait du bruit)");
        using var capture = new DiscordCapture(ProcessLister.Snapshot);
        var frames = 0;
        var last = double.NegativeInfinity;
        capture.Level += db => { Interlocked.Increment(ref frames); last = db; };
        capture.Start();

        var attached = false;
        for (var i = 0; i < 50 && !attached; i++)
        {
            attached = capture.Attached;
            if (!attached) await Task.Delay(100);
        }
        if (!attached)
        {
            Fail($"Discord non attaché après 5 s{(capture.LastError is null ? " (Discord est-il lancé ?)" : " : " + capture.LastError)}");
            return;
        }
        Pass("attaché au processus Discord");

        Console.WriteLine("  Écoute 5 s (fais parler quelqu'un sur Discord)…");
        for (var i = 1; i <= 5; i++)
        {
            await Task.Delay(1000);
            Info($"t={i} s  trames reçues={frames}  dernier niveau={Db(last)}");
        }
        if (!capture.Attached) Fail("détaché de Discord pendant l'écoute");
        else Pass(frames > 0 ? $"{frames} trames reçues de Discord" : "attaché, aucune trame (Discord silencieux : normal)");
    }

    // 5. Direct -----------------------------------------------------------------------------------
    private static async Task StepDirect(WindowsDeviceCatalog catalog, AudioDeviceInfo? micInfo, AudioDeviceInfo? cableInfo)
    {
        Console.WriteLine();
        Console.WriteLine("[5/5] Direct : 2 s de micro envoyées vers CABLE Input");
        if (cableInfo is null) { Fail("CABLE Input introuvable : étape impossible."); return; }
        var cableDevice = catalog.Open(cableInfo.Id);
        if (cableDevice is null) { Fail("CABLE Input n'est plus actif."); return; }
        var micDevice = OpenMic(catalog, micInfo);
        if (micDevice is null) { cableDevice.Dispose(); return; }

        using (cableDevice)
        using (micDevice)
        using (var mic = new MicCapture(micDevice))
        {
            var buffer = new LatencyCappedWaveProvider(new WaveFormat(AudioConstants.BusSampleRate, 16, 1), TimeSpan.FromSeconds(0.2));
            string? lost = null;
            var sent = 0L;
            mic.Bus48k += b => { buffer.AddSamples(b, 0, b.Length); Interlocked.Add(ref sent, b.Length); };
            mic.Lost += r => lost = r;
            RenderOutput output;
            try { output = new RenderOutput(cableDevice, buffer, 1f); }
            catch (Exception e) { Fail($"Sortie vers CABLE Input impossible : {e.Message}"); return; }
            using (output)
            {
                output.Lost += r => lost = r;
                try { mic.Start(); output.Start(); }
                catch (Exception e) { Fail($"Démarrage impossible : {e.Message}"); return; }

                Console.WriteLine("  Parle maintenant : regarde l'indicateur vocal dans Discord (micro Discord = « CABLE Output »).");
                await Task.Delay(2000);
            }
            if (lost is not null) Fail(lost);
            else if (sent >= 48000 * 2 * 1.5) Pass($"{sent} octets de micro envoyés vers CABLE Input sans erreur (indicateur Discord à confirmer à l'œil)");
            else Fail($"seulement {sent} octets envoyés en 2 s");
        }
    }
}
