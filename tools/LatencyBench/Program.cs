// Latency bench (developer tool, never shipped). Streams SYNTHETIC French utterances (see make-utterances.ps1) to the
// real Gemini Live Translate API through Core's NoiseGate and GeminiLiveSession, in real time (100 ms frames), and
// measures, per variant of the "speech tail" (digital silence after the gate closes, audioStreamEnd), whether the
// first and last words come back and how long after the end of speech.
//
// It never opens a microphone or a speaker. The API key is read from the file given with --key-file and is never
// printed. Usage (Windows dotnet):
//   dotnet LatencyBench.dll --wav-dir <dir> --key-file <file> --out <results.jsonl> [--runs 2]
//       [--variants "V0:tail=0;V2:tail=2000;V4:end=close;V5:tail=2000,end=after;P6:preroll=600"]
//       [--only ok,record] [--dry]
// Each variant spec: name:key=value,...  keys: tail (ms of zero frames after the gate closes), end (close | after:
// send audioStreamEnd when the gate closes / when the tail ends), preroll (ms), hangover (ms), gain (dB applied to the
// voice before the gate, e.g. -22 for a soft speaker: quiet onsets then fall under the gate threshold).

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Polyglotte.Core.Audio;
using Polyglotte.Core.Gemini;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

var opts = Args.Parse(args);
var utterances = Utterance.All(opts.WavDir).Where(u => opts.Only is null || opts.Only.Contains(u.Name)).ToList();
var key = opts.Dry ? "" : File.ReadAllText(opts.KeyFile ?? throw new ArgumentException("--key-file is required")).Trim();

using var output = opts.Out is null ? null : new StreamWriter(opts.Out, append: true, new UTF8Encoding(false));
var results = new List<TrialResult>();
foreach (var variant in opts.Variants)
    for (var run = 1; run <= opts.Runs; run++)
        foreach (var utt in utterances)
        {
            var trial = new Trial(variant, run, utt, opts.Dry ? null : key);
            List<TrialResult> rs;
            try { rs = await trial.RunAsync(); }
            catch (Exception ex)
            {
                Console.WriteLine($"{variant.Name} run{run} {utt.Name}: FAILED {ex.GetType().Name}: {Redact(ex.Message, key)}");
                continue;
            }
            foreach (var r in rs)
            {
                results.Add(r);
                Console.WriteLine(r.OneLine());
                output?.WriteLine(JsonSerializer.Serialize(r));
                output?.Flush();
            }
        }

Console.WriteLine();
Console.WriteLine(Summary.Table(results));
return 0;

static string Redact(string s, string key) => key.Length == 0 ? s : s.Replace(key, "***");

sealed record Variant(string Name, int TailMs, string? End, int PreRollMs, int HangoverMs, double GainDb)
{
    public static Variant Parse(string spec)
    {
        var parts = spec.Split(':', 2);
        int tail = 0, preRoll = 300, hangover = 600;
        double gain = 0;
        string? end = null;
        if (parts.Length == 2)
            foreach (var kv in parts[1].Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var p = kv.Split('=', 2);
                switch (p[0].Trim())
                {
                    case "tail": tail = int.Parse(p[1]); break;
                    case "end": end = p[1].Trim(); break;
                    case "preroll": preRoll = int.Parse(p[1]); break;
                    case "hangover": hangover = int.Parse(p[1]); break;
                    case "gain": gain = double.Parse(p[1], CultureInfo.InvariantCulture); break;
                    default: throw new ArgumentException($"unknown variant key {p[0]}");
                }
            }
        return new Variant(parts[0].Trim(), tail, end, preRoll, hangover, gain);
    }
}

sealed record Args(string WavDir, string? KeyFile, string? Out, int Runs, IReadOnlyList<Variant> Variants, HashSet<string>? Only, bool Dry)
{
    private const string DefaultVariants =
        "V0:tail=0;V1:tail=1000;V2:tail=2000;V3:tail=3000;V4:end=close;V5:tail=2000,end=after;P6:preroll=600";

    public static Args Parse(string[] a)
    {
        string? wav = null, key = null, outPath = null, variants = DefaultVariants;
        var runs = 2;
        HashSet<string>? only = null;
        var dry = false;
        for (var i = 0; i < a.Length; i++)
            switch (a[i])
            {
                case "--wav-dir": wav = a[++i]; break;
                case "--key-file": key = a[++i]; break;
                case "--out": outPath = a[++i]; break;
                case "--runs": runs = int.Parse(a[++i]); break;
                case "--variants": variants = a[++i]; break;
                case "--only": only = a[++i].Split(',').ToHashSet(); break;
                case "--dry": dry = true; break;
                default: throw new ArgumentException($"unknown argument {a[i]}");
            }
        return new Args(wav ?? throw new ArgumentException("--wav-dir is required"), key, outPath, runs,
            variants.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(Variant.Parse).ToList(), only, dry);
    }
}

/// <summary>One spoken segment and the words that must come back (lowercase alternatives).</summary>
sealed record Segment(string Wav, string[] InFirst, string[] InLast, string[] OutFirst, string[] OutLast);

sealed record Utterance(string Name, string Dir, IReadOnlyList<Segment> Segments, int GapMs)
{
    public static IEnumerable<Utterance> All(string dir)
    {
        yield return One("ok", dir, ["ok", "okay"], ["marche"], ["ok", "okay", "alright", "all"], ["works", "work", "good", "fine", "deal", "great", "right", "sounds"]);
        yield return One("oui", dir, ["oui"], ["oui"], ["yes", "yeah", "yep"], ["yes", "yeah", "yep"]);
        yield return One("tank", dir, ["tank"], ["recule"], ["tank"], ["back", "retreat", "fall", "away", "off"]);
        yield return One("record", dir, ["tu"], ["enregistrement"], ["you", "can"], ["recording"]);
        yield return One("mana", dir, ["je"], ["secondes"], ["i", "i'm", "i've", "i'm", "out", "no"], ["seconds", "ten", "10"]);
        yield return new Utterance("seq", dir,
        [
            new Segment("seq-a", ["on"], ["maintenant"], ["we", "we're", "let's", "attack", "attacking"], ["now"]),
            new Segment("seq-b", ["garde"], ["phase"], ["keep", "save", "hold", "guard"], ["phase"]),
        ], 4000);
    }

    private static Utterance One(string name, string dir, string[] inFirst, string[] inLast, string[] outFirst, string[] outLast) =>
        new(name, dir, [new Segment(name, inFirst, inLast, outFirst, outLast)], 0);
}

sealed record Ev(double T, string Kind, string? Text, double Db);

sealed record TrialResult(
    string Variant, int Run, string Utterance, string Segment,
    string InputText, string OutputText,
    bool InFirst, bool InLast, bool OutFirst, bool OutLast,
    double? LastKeywordAfterEos, double? LastOutTextAfterEos, double? LastVoiceAfterEos, double? TurnCompleteAfterEos,
    double SentSeconds, double TailSeconds, long InTokens, long OutTokens)
{
    public string OneLine() => string.Format(CultureInfo.InvariantCulture,
        "{0,-3} r{1} {2,-6} {3,-6} in[{4}{5}] out[{6}{7}] lastKw={8,5} lastTxt={9,5} lastVoice={10,5} sent={11:0.0}s (tail {12:0.0}) | IN: {13} | OUT: {14}",
        Variant, Run, Utterance, Segment, InFirst ? "F" : "-", InLast ? "L" : "-", OutFirst ? "F" : "-", OutLast ? "L" : "-",
        Fmt(LastKeywordAfterEos), Fmt(LastOutTextAfterEos), Fmt(LastVoiceAfterEos), SentSeconds, TailSeconds, InputText.Trim(), OutputText.Trim());

    public static string Fmt(double? s) => s is { } v ? v.ToString("0.00", CultureInfo.InvariantCulture) : "—";
}

sealed class Trial(Variant variant, int run, Utterance utt, string? key)
{
    private const int Frame = AudioConstants.InputFrameBytes;
    private const double ThresholdDbfs = -45;
    private const int LeadMs = 1000;
    private const int ObserveMs = 8000;
    private const double VoiceDbfs = -50;

    private readonly ConcurrentQueue<Ev> _events = new();
    private readonly Stopwatch _clock = new();
    private long _inTokens, _outTokens;

    private double Now => _clock.Elapsed.TotalSeconds;

    public async Task<List<TrialResult>> RunAsync()
    {
        // Timeline of "microphone" frames: lead silence, segment(s) with gaps, observation silence. A faint noise floor
        // (-65 dBFS, below the gate) stands in for a real microphone; tail frames are pure digital zeros.
        var noise = new Random(42);
        var pcm = new List<short>();
        var segRanges = new List<(int StartFrame, int EndFrame)>();
        void Silence(int ms) { for (var i = 0; i < ms * 16; i++) pcm.Add(0); }
        Silence(LeadMs);
        for (var s = 0; s < utt.Segments.Count; s++)
        {
            if (s > 0) Silence(utt.GapMs);
            var gain = Math.Pow(10, variant.GainDb / 20);
            var samples = ReadWav(Path.Combine(utt.Dir, utt.Segments[s].Wav + ".wav")).Select(x => (short)Math.Round(x * gain));
            var start = pcm.Count;
            pcm.AddRange(samples);
            segRanges.Add((start / (Frame / 2), (pcm.Count - 1) / (Frame / 2)));
        }
        Silence(ObserveMs);
        while (pcm.Count % (Frame / 2) != 0) pcm.Add(0);
        var frames = new List<byte[]>();
        for (var i = 0; i < pcm.Count; i += Frame / 2)
        {
            var f = new byte[Frame];
            for (var j = 0; j < Frame / 2; j++)
            {
                var v = Math.Clamp(pcm[i + j] + noise.Next(-30, 31), short.MinValue, short.MaxValue);
                BitConverter.TryWriteBytes(f.AsSpan(j * 2), (short)v);
            }
            frames.Add(f);
        }

        // Last loud frame of each segment = end of speech; first loud frame = start of speech.
        var lastLoud = segRanges.Select(r => Enumerable.Range(r.StartFrame, r.EndFrame - r.StartFrame + 1)
            .Last(i => Levels.RmsDbfs(frames[i]) >= ThresholdDbfs)).ToList();
        var firstLoud = segRanges.Select(r => Enumerable.Range(r.StartFrame, r.EndFrame - r.StartFrame + 1)
            .First(i => Levels.RmsDbfs(frames[i]) >= ThresholdDbfs)).ToList();

        var gate = new NoiseGate(new GateOptions(ThresholdDbfs, variant.PreRollMs, variant.HangoverMs));
        var tailFrames = variant.TailMs / AudioConstants.FrameMs;
        var tailLeft = 0;
        var sendEndClose = variant.End == "close";
        var sendEndAfter = variant.End == "after";
        var pendingEnd = false;
        gate.Opened += () => tailLeft = 0;
        gate.Closed += () =>
        {
            tailLeft = tailFrames;
            if (sendEndClose || (sendEndAfter && tailFrames == 0)) pendingEnd = true;
        };

        await using var session = key is null ? null : new GeminiLiveSession(() => new ClientWebSocketTransport(), key, TimeProvider.System);
        if (session is not null)
        {
            session.EventReceived += ev =>
            {
                var t = Now;
                switch (ev)
                {
                    case AudioOut a: _events.Enqueue(new Ev(t, "audio", null, Levels.RmsDbfs(a.Pcm24k))); break;
                    case InputTranscript it: _events.Enqueue(new Ev(t, "in", it.Text, 0)); break;
                    case OutputTranscript ot: _events.Enqueue(new Ev(t, "out", ot.Text, 0)); break;
                    case TurnComplete: _events.Enqueue(new Ev(t, "turn", null, 0)); break;
                    case Usage u:
                        Interlocked.Add(ref _inTokens, u.InputTokens);
                        Interlocked.Add(ref _outTokens, u.OutputTokens);
                        break;
                    case ServerError e: _events.Enqueue(new Ev(t, "error", e.Message, 0)); break;
                }
            };
            session.Closed += reason => _events.Enqueue(new Ev(Now, "closed", reason, 0));
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await session.ConnectAsync(new GeminiSetup(GeminiMessages.Model, "en", true), cts.Token);
        }

        var sentTimes = new double[frames.Count]; // wall time at which each mic frame was sent (NaN if gated out)
        Array.Fill(sentTimes, double.NaN);
        var firstSentOfSegment = new double[utt.Segments.Count];
        Array.Fill(firstSentOfSegment, double.NaN);
        double sentSeconds = 0, tailSeconds = 0;
        var zero = new byte[Frame];
        var dryLog = new StringBuilder();

        _clock.Start();
        for (var k = 0; k < frames.Count; k++)
        {
            var wait = k * AudioConstants.FrameMs / 1000.0 - Now;
            if (wait > 0) await Task.Delay(TimeSpan.FromSeconds(wait));
            var passed = gate.Process(frames[k]);
            foreach (var f in passed)
            {
                if (session is not null) await session.SendAudioAsync(f, CancellationToken.None);
                sentSeconds += 0.1;
            }
            if (passed.Count > 0)
            {
                sentTimes[k] = Now;
                for (var s = 0; s < segRanges.Count; s++)
                    if (double.IsNaN(firstSentOfSegment[s]) && k >= segRanges[s].StartFrame && k <= segRanges[s].EndFrame) firstSentOfSegment[s] = Now;
            }
            else if (tailLeft > 0)
            {
                if (session is not null) await session.SendAudioAsync(zero, CancellationToken.None);
                sentSeconds += 0.1;
                tailSeconds += 0.1;
                if (--tailLeft == 0 && sendEndAfter) pendingEnd = true;
            }
            if (pendingEnd)
            {
                pendingEnd = false;
                if (session is not null) await session.SendAudioStreamEndAsync(CancellationToken.None);
                _events.Enqueue(new Ev(Now, "streamEnd", null, 0));
            }
            if (key is null)
                dryLog.Append(CultureInfo.InvariantCulture, $"{k}:{Levels.RmsDbfs(frames[k]):0}{(passed.Count > 0 ? $"+{passed.Count}" : tailLeft > 0 ? "t" : "")} ");
        }
        _clock.Stop();
        if (key is null) Console.WriteLine($"{utt.Name} first={string.Join(',', firstLoud)} last={string.Join(',', lastLoud)}\n{dryLog}");

        var events = _events.ToList();
        var results = new List<TrialResult>();
        for (var s = 0; s < utt.Segments.Count; s++)
        {
            var seg = utt.Segments[s];
            var eos = sentTimes[lastLoud[s]];
            // A segment's output is everything received after its first frame was sent, and before the next segment's
            // first frame was sent (the second half of the question: does the tail come back WITHOUT new speech?).
            var from = firstSentOfSegment[s];
            var to = s + 1 < utt.Segments.Count ? firstSentOfSegment[s + 1] : double.MaxValue;
            var mine = events.Where(e => e.T >= from && e.T < to).ToList();
            var inText = string.Concat(mine.Where(e => e.Kind == "in").Select(e => e.Text));
            var outEvents = mine.Where(e => e.Kind == "out").ToList();
            var outText = string.Concat(outEvents.Select(e => e.Text));
            double? lastKw = null;
            var acc = new StringBuilder();
            foreach (var e in outEvents)
            {
                acc.Append(e.Text);
                if (Has(acc.ToString(), seg.OutLast)) { lastKw = e.T - eos; break; }
            }
            var lastTxt = outEvents.Count > 0 ? outEvents[^1].T - eos : (double?)null;
            var voice = mine.Where(e => e.Kind == "audio" && e.Db >= VoiceDbfs).ToList();
            var lastVoice = voice.Count > 0 ? voice[^1].T - eos : (double?)null;
            var turn = mine.Where(e => e.Kind == "turn" && e.T >= eos).Select(e => e.T - eos).Cast<double?>().FirstOrDefault();
            results.Add(new TrialResult(variant.Name, run, utt.Name, seg.Wav, inText, outText,
                Has(inText, seg.InFirst), Has(inText, seg.InLast), Has(outText, seg.OutFirst), Has(outText, seg.OutLast),
                lastKw, lastTxt, lastVoice, turn,
                s == 0 ? Math.Round(sentSeconds, 1) : 0, s == 0 ? Math.Round(tailSeconds, 1) : 0,
                s == 0 ? Interlocked.Read(ref _inTokens) : 0, s == 0 ? Interlocked.Read(ref _outTokens) : 0));
        }
        foreach (var e in events.Where(e => e.Kind is "error" or "closed"))
            Console.WriteLine($"  [{e.Kind}] {e.Text}");
        return results;
    }

    private static bool Has(string text, string[] words)
    {
        var tokens = Regex.Split(text.ToLowerInvariant().Replace('’', '\''), @"[^\p{L}\p{N}']+").ToHashSet();
        return words.Any(w => tokens.Any(t => t == w || t.EndsWith("'" + w, StringComparison.Ordinal)));
    }

    private static short[] ReadWav(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var pos = 12;
        while (pos + 8 <= bytes.Length)
        {
            var id = Encoding.ASCII.GetString(bytes, pos, 4);
            var size = BitConverter.ToInt32(bytes, pos + 4);
            if (id == "fmt ")
            {
                var channels = BitConverter.ToInt16(bytes, pos + 10);
                var rate = BitConverter.ToInt32(bytes, pos + 12);
                var bits = BitConverter.ToInt16(bytes, pos + 22);
                if (channels != 1 || rate != 16000 || bits != 16) throw new InvalidDataException($"{path}: need 16 kHz mono Int16");
            }
            if (id == "data")
            {
                var n = Math.Min(size, bytes.Length - pos - 8) / 2;
                var samples = new short[n];
                Buffer.BlockCopy(bytes, pos + 8, samples, 0, n * 2);
                return samples;
            }
            pos += 8 + size + (size & 1);
        }
        throw new InvalidDataException($"{path}: no data chunk");
    }
}

static class Summary
{
    public static string Table(IReadOnlyList<TrialResult> results)
    {
        var sb = new StringBuilder();
        sb.AppendLine("| Variant | Segments | In first/last | Out first/last | Last kw after EOS (median, max) | Last voice after EOS (median) | Sent s / trial (tail) |");
        sb.AppendLine("|---|---|---|---|---|---|---|");
        foreach (var g in results.GroupBy(r => r.Variant))
        {
            var n = g.Count();
            var kws = g.Where(r => r.LastKeywordAfterEos is not null).Select(r => r.LastKeywordAfterEos!.Value).OrderBy(x => x).ToList();
            var voices = g.Where(r => r.LastVoiceAfterEos is not null).Select(r => r.LastVoiceAfterEos!.Value).OrderBy(x => x).ToList();
            var trials = g.Where(r => r.SentSeconds > 0).ToList();
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "| {0} | {1} | {2}/{3} | {4}/{5} | {6} , {7} | {8} | {9:0.0} ({10:0.0}) |",
                g.Key, n, g.Count(r => r.InFirst), g.Count(r => r.InLast), g.Count(r => r.OutFirst), g.Count(r => r.OutLast),
                TrialResult.Fmt(Median(kws)), TrialResult.Fmt(kws.Count > 0 ? kws[^1] : null), TrialResult.Fmt(Median(voices)),
                trials.Count > 0 ? trials.Average(r => r.SentSeconds) : 0, trials.Count > 0 ? trials.Average(r => r.TailSeconds) : 0));
        }
        return sb.ToString();
    }

    private static double? Median(List<double> sorted) => sorted.Count == 0 ? null : sorted[sorted.Count / 2];
}
