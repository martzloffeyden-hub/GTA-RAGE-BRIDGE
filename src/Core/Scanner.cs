// Police scanner: plays LSPDFR's own dispatch WAV library (lspdfr\audio\scanner, already on disk) for
// Functions.PlayScannerAudio(...). Phrases are stitched into one buffer (resampled to 32 kHz, radio band-pass,
// volume) on a background thread and played with SoundPlayer, so the game thread never waits on audio.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Media;
using System.Threading;
using Rage;

namespace RageBridge
{
    public static class Scanner
    {
        static readonly Dictionary<string, List<string>> index = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        static readonly Queue<List<string>> queue = new Queue<List<string>>();
        static readonly HashSet<string> missing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static Thread worker;
        static volatile bool busy;
        public static volatile bool Paused;
        public static bool Busy { get { lock (queue) return busy || queue.Count > 0; } }
        public static ICollection<string> Keys { get { lock (index) return index.Keys.ToList(); } }
        public static int FileCount;

        public static void Init()
        {
            var t = new Thread(() =>
            {
                try
                {
                    string root = Path.Combine(Path.Combine(Paths.LspdfrData, "audio"), "scanner");
                    string sfx = Path.Combine(Path.Combine(Paths.LspdfrData, "audio"), "sfx");
                    var files = new List<string>();
                    if (Directory.Exists(root)) files.AddRange(Directory.GetFiles(root, "*.wav", SearchOption.AllDirectories));
                    if (Directory.Exists(sfx)) files.AddRange(Directory.GetFiles(sfx, "*.wav", SearchOption.AllDirectories));
                    lock (index)
                        foreach (string f in files)
                        {
                            string key = ScannerRules.KeyFromFile(f);
                            List<string> l;
                            if (!index.TryGetValue(key, out l)) index[key] = l = new List<string>();
                            l.Add(f);
                        }
                    FileCount = files.Count;
                    Log.Write("Scanner: " + files.Count + " WAV, " + index.Count + " phrases");
                }
                catch (Exception e) { Log.Error("scanner index", e); }
            }) { IsBackground = true, Name = "RageBridge scanner index" };
            t.Start();
            worker = new Thread(Worker) { IsBackground = true, Name = "RageBridge scanner" };
            worker.Start();
        }

        public static bool Has(string key) { lock (index) return index.ContainsKey(key); }
        public static string FirstKeyContaining(params string[] parts)
        {
            lock (index) return index.Keys.FirstOrDefault(k => parts.All(p => k.IndexOf(p, StringComparison.OrdinalIgnoreCase) >= 0));
        }

        // LSPDFR syntax: space separated phrase keys; IN_OR_ON_POSITION expands to "in <area>" for the position.
        public static void Play(string sound, Vector3? position)
        {
            var tokens = ScannerRules.Tokenize(sound);
            if (tokens.Count == 0) return;
            var expanded = new List<string>();
            foreach (string t in tokens)
            {
                if (t == "IN_OR_ON_POSITION" || t == "IN_OR_ON_POSITION_NOPAUSE")
                {
                    if (position.HasValue)
                    {
                        string area = Zones.At(position.Value).AudioName;
                        if (area != null) { expanded.Add("IN"); expanded.Add(area); }
                    }
                    continue;
                }
                expanded.Add(t);
            }
            var files = new List<string>();
            string intro = Pick("INTRO"); if (intro != null) files.Add(intro);
            foreach (string k in expanded) { string f = Pick(k); if (f != null) files.Add(f); }
            string outro = Pick("OUTRO"); if (outro != null && files.Count > 1) files.Add(outro);
            if (files.Count <= (intro != null ? 1 : 0)) return;
            lock (queue) { if (queue.Count < 4) queue.Enqueue(files); }
        }

        public static void PlaySfx(string key)
        {
            string f = Pick(key);
            if (f != null) lock (queue) { if (queue.Count < 4) queue.Enqueue(new List<string> { f }); }
        }

        static string Pick(string key)
        {
            lock (index)
            {
                List<string> l;
                if (index.TryGetValue(key, out l) && l.Count > 0) return l[Rng.Next(l.Count)];
                if (missing.Add(key)) Log.Write("Scanner: no audio for '" + key + "'");
            }
            return null;
        }

        static void Worker()
        {
            while (true)
            {
                List<string> job = null;
                // Paused (pause menu / loading): keep the queue until the game resumes.
                if (!Paused) lock (queue) if (queue.Count > 0) job = queue.Dequeue();
                if (job == null) { Thread.Sleep(120); continue; }
                busy = true;
                try
                {
                    var parts = new List<short[]>();
                    foreach (string f in job)
                    {
                        int rate; short[] pcm = AudioDsp.ReadWav(File.ReadAllBytes(f), out rate);
                        if (pcm == null) continue;
                        parts.Add(AudioDsp.Resample(pcm, rate, 32000));
                        parts.Add(new short[32000 * 45 / 1000]); // 45 ms gap between phrases
                    }
                    short[] all = parts.SelectMany(p => p).ToArray();
                    if (Config.RadioFilter) all = AudioDsp.Radio(all, 32000);
                    all = AudioDsp.Gain(all, Config.ScannerVolume);
                    using (var ms = new MemoryStream(AudioDsp.WriteWav(all, 32000)))
                    using (var player = new SoundPlayer(ms)) player.PlaySync();
                }
                catch (Exception e) { Log.Error("scanner play", e); }
                busy = false;
            }
        }
    }

    // Pure audio helpers (unit-tested): PCM16 WAV parse/write, linear resampling, radio band-pass, gain.
    public static class AudioDsp
    {
        public static short[] ReadWav(byte[] b, out int rate)
        {
            rate = 0;
            if (b == null || b.Length < 44 || b[0] != 'R' || b[1] != 'I' || b[2] != 'F' || b[3] != 'F') return null;
            int channels = 1, bits = 16, pos = 12;
            while (pos + 8 <= b.Length)
            {
                string id = System.Text.Encoding.ASCII.GetString(b, pos, 4);
                int size = BitConverter.ToInt32(b, pos + 4);
                int body = pos + 8;
                if (id == "fmt ")
                {
                    if (BitConverter.ToInt16(b, body) != 1) return null; // PCM only
                    channels = BitConverter.ToInt16(b, body + 2);
                    rate = BitConverter.ToInt32(b, body + 4);
                    bits = BitConverter.ToInt16(b, body + 14);
                }
                else if (id == "data")
                {
                    if (bits != 16 || channels < 1 || rate <= 0) return null;
                    int n = Math.Min(size, b.Length - body) / 2 / channels;
                    var o = new short[n];
                    for (int i = 0; i < n; i++)
                    {
                        int acc = 0;
                        for (int c = 0; c < channels; c++) acc += BitConverter.ToInt16(b, body + (i * channels + c) * 2);
                        o[i] = (short)(acc / channels);
                    }
                    return o;
                }
                pos = body + size + (size & 1);
            }
            return null;
        }

        public static byte[] WriteWav(short[] pcm, int rate)
        {
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            w.Write(new[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F' }); w.Write(36 + pcm.Length * 2);
            w.Write(new[] { (byte)'W', (byte)'A', (byte)'V', (byte)'E', (byte)'f', (byte)'m', (byte)'t', (byte)' ' });
            w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write(new[] { (byte)'d', (byte)'a', (byte)'t', (byte)'a' }); w.Write(pcm.Length * 2);
            foreach (short s in pcm) w.Write(s);
            w.Flush();
            return ms.ToArray();
        }

        public static short[] Resample(short[] pcm, int from, int to)
        {
            if (from == to || pcm.Length == 0) return pcm;
            int n = (int)((long)pcm.Length * to / from);
            var o = new short[n];
            for (int i = 0; i < n; i++)
            {
                double src = (double)i * from / to;
                int a = (int)src; int b2 = Math.Min(a + 1, pcm.Length - 1);
                double f = src - a;
                o[i] = (short)(pcm[a] * (1 - f) + pcm[b2] * f);
            }
            return o;
        }

        // Police radio feel: ~300 Hz high-pass, ~3.2 kHz low-pass, light saturation.
        public static short[] Radio(short[] pcm, int rate)
        {
            var o = new short[pcm.Length];
            double hpA = Math.Exp(-2 * Math.PI * 300.0 / rate), lpA = Math.Exp(-2 * Math.PI * 3200.0 / rate);
            double hpPrevIn = 0, hpPrevOut = 0, lp = 0;
            for (int i = 0; i < pcm.Length; i++)
            {
                double x = pcm[i] / 32768.0;
                double hp = hpA * (hpPrevOut + x - hpPrevIn); hpPrevIn = x; hpPrevOut = hp;
                lp = (1 - lpA) * hp + lpA * lp;
                double y = Math.Tanh(lp * 1.8) / Math.Tanh(1.8);
                o[i] = (short)Math.Max(-32767, Math.Min(32767, y * 32767));
            }
            return o;
        }

        public static short[] Gain(short[] pcm, float g)
        {
            var o = new short[pcm.Length];
            for (int i = 0; i < pcm.Length; i++) o[i] = (short)Math.Max(-32767, Math.Min(32767, pcm[i] * g));
            return o;
        }
    }
}
