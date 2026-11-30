using System.Text.Json;

/// <summary>
/// River-first rivers, the way badsadcode/river builds them (Tom: "it's nothing like in River Game"). The generator's
/// rivers reach the tiles as a 2 m grid of wet samples with a stepped surface (reach 50 by the first home drops in 52
/// steps), in narrow cuts that don't follow a bed. Here, from each reach's centre line (rivers.json):
/// <list type="bullet">
/// <item>the line is resampled every 2 m (Catmull-Rom), its surface smoothed along it (~60 m) and kept running
/// downhill, its width at least 5 m (1.4x the generator's) and depth 1-3 m;</item>
/// <item>the ground is carved to River's cross-section: a rounded bed under the water, a low bank easing up 0.5 m
/// over 3 m, then back into the land over 14 m;</item>
/// <item>water is exactly the channel (the old stepped water near the river is removed);</item>
/// <item>river_lines.json gets the processed lines, so the game builds its water ribbons from the same numbers.</item>
/// </list>
/// </summary>
static class RiverCarver
{
    public sealed record Line(int Id, float[] X, float[] Z, float[] S, float[] W, float[] D)
    {
        /// <summary>Per point: signed curvature (radians per metre, + turning left), bank style (-1 reedy shelf ..
        /// +1 rocky step), and how much of a ford it is (0..1: where a road crosses, wide and shallow).</summary>
        public float[] K = Array.Empty<float>(), B = Array.Empty<float>(), F = Array.Empty<float>();
    }

    const float Blend = 12, MaxRiseWidth = 9;

    public static List<Line> Load(string dir)
    {
        var path = Path.Combine(dir, "rivers.json");
        var lines = new List<Line>();
        if (!File.Exists(path)) return lines;
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        foreach (var r in doc.RootElement.GetProperty("reaches").EnumerateArray())
        {
            var pts = r.GetProperty("pts").EnumerateArray().Select(p => p.EnumerateArray().Select(v => v.GetDouble()).ToArray()).ToList();
            if (pts.Count < 3) continue;
            lines.Add(Resample(r.GetProperty("id").GetInt32(), pts));
        }
        return lines;
    }

    /// <summary>Every 2 m along a Catmull-Rom spline through the points; surface smoothed and monotone.</summary>
    static Line Resample(int id, List<double[]> p)
    {
        var xs = new List<float>(); var zs = new List<float>(); var ss = new List<float>(); var ws = new List<float>(); var ds = new List<float>();
        double[] At(int i) => p[Math.Clamp(i, 0, p.Count - 1)];
        for (int i = 0; i < p.Count - 1; i++)
        {
            var a = At(i - 1); var b = At(i); var c = At(i + 1); var d = At(i + 2);
            double len = Math.Sqrt((c[0] - b[0]) * (c[0] - b[0]) + (c[1] - b[1]) * (c[1] - b[1]));
            int n = Math.Max(1, (int)Math.Round(len / 2));
            for (int k = 0; k < n; k++)
            {
                double t = k / (double)n, t2 = t * t, t3 = t2 * t;
                double Cr(int j) => .5 * (2 * b[j] + (-a[j] + c[j]) * t + (2 * a[j] - 5 * b[j] + 4 * c[j] - d[j]) * t2 + (-a[j] + 3 * b[j] - 3 * c[j] + d[j]) * t3);
                double Lin(int j) => b[j] + (c[j] - b[j]) * t;
                xs.Add((float)Cr(0)); zs.Add((float)Cr(1)); ss.Add((float)Lin(2));
                ws.Add((float)Math.Max(5, Lin(3) * 1.4)); ds.Add((float)Math.Clamp(Lin(4), 1, 3));
            }
        }
        var last = p[^1];
        xs.Add((float)last[0]); zs.Add((float)last[1]); ss.Add((float)last[2]); ws.Add((float)Math.Max(5, last[3] * 1.4)); ds.Add((float)Math.Clamp(last[4], 1, 3));
        // Smooth the surface over ±15 samples (30 m each way), then never let it rise.
        var s = ss.ToArray(); var sm = new float[s.Length];
        for (int i = 0; i < s.Length; i++)
        {
            double sum = 0; int cnt = 0;
            for (int j = Math.Max(0, i - 15); j <= Math.Min(s.Length - 1, i + 15); j++) { sum += s[j]; cnt++; }
            sm[i] = (float)(sum / cnt);
        }
        sm[0] = Math.Max(sm[0], s[0] - .2f);
        for (int i = 1; i < sm.Length; i++) sm[i] = Math.Min(sm[i], sm[i - 1] - .002f);
        // Width and depth change slowly too.
        float[] Smooth(List<float> v) { var o = new float[v.Count]; for (int i = 0; i < v.Count; i++) { float sum = 0; int c = 0; for (int j = Math.Max(0, i - 10); j <= Math.Min(v.Count - 1, i + 10); j++) { sum += v[j]; c++; } o[i] = sum / c; } return o; }
        return new Line(id, xs.ToArray(), zs.ToArray(), sm, Smooth(ws), Smooth(ds));
    }

    /// <summary>Nearest point of any line within reach: (line, fractional index, distance).</summary>
    sealed class Index
    {
        readonly Dictionary<(int, int), List<(int L, int I)>> _cells = new();
        readonly List<Line> _lines;
        const float Cell = 16;
        public Index(List<Line> lines)
        {
            _lines = lines;
            for (int l = 0; l < lines.Count; l++)
                for (int i = 0; i < lines[l].X.Length - 1; i++)
                {
                    var key = ((int)Math.Floor(lines[l].X[i] / Cell), (int)Math.Floor(lines[l].Z[i] / Cell));
                    if (!_cells.TryGetValue(key, out var list)) _cells[key] = list = new();
                    list.Add((l, i));
                }
        }
        public bool Nearest(float x, float z, float reach, out int line, out float at, out float dist) => Nearest(x, z, reach, out line, out at, out dist, out _);

        /// <summary>... and which side of the line the point is (+1 left of the flow, -1 right).</summary>
        public bool Nearest(float x, float z, float reach, out int line, out float at, out float dist, out float side)
        {
            line = -1; at = 0; dist = float.MaxValue; side = 1;
            int r = (int)Math.Ceiling(reach / Cell) + 1, cx = (int)Math.Floor(x / Cell), cz = (int)Math.Floor(z / Cell);
            for (int j = cz - r; j <= cz + r; j++)
            for (int i = cx - r; i <= cx + r; i++)
            {
                if (!_cells.TryGetValue((i, j), out var list)) continue;
                foreach (var (l, k) in list)
                {
                    var L = _lines[l];
                    float ax = L.X[k], az = L.Z[k], bx = L.X[k + 1], bz = L.Z[k + 1];
                    float dx = bx - ax, dz = bz - az, len2 = dx * dx + dz * dz;
                    float t = len2 > 0 ? Math.Clamp(((x - ax) * dx + (z - az) * dz) / len2, 0, 1) : 0;
                    float px = ax + dx * t - x, pz = az + dz * t - z, d = MathF.Sqrt(px * px + pz * pz);
                    if (d < dist) { dist = d; line = l; at = k + t; side = dx * (z - az) - dz * (x - ax) >= 0 ? 1 : -1; }
                }
            }
            return line >= 0 && dist <= reach;
        }
    }

    // ================================================================= shaping (Tom: "bigger, wider, with varied banks")

    static float Hash(int line, int i, int salt) { uint h = (uint)(line * 73856093 ^ i * 19349663 ^ salt * 83492791); h = (h ^ (h >> 13)) * 1274126177u; return (h & 0xFFFF) / 65535f * 2 - 1; }
    /// <summary>Slow 1-D value noise along a line, -1..1: <paramref name="period"/> metres between knots.</summary>
    static float Noise(int line, float metres, float period, int salt)
    {
        float f = metres / period; int i = (int)MathF.Floor(f); float t = f - i; t = t * t * (3 - 2 * t);
        return Hash(line, i, salt) * (1 - t) + Hash(line, i + 1, salt) * t;
    }

    /// <summary>
    /// The rivers the way a boat needs them: width from the generator's (which follows the flow) scaled up 3.4x, 8 to
    /// 42 m, varying along the river (pools and narrows), depth 1.8 to 4 m. Kept clear of the settlements and fields
    /// placed before (the water stops 5 m short); where a road crosses, a ford (wide, 0.55 m deep). Curvature and a
    /// bank style per point for <see cref="Carve"/>: cut banks on the outside of bends, beaches on the inside, and on
    /// the straights a mix of reedy shelves, rocky steps and ordinary banks.
    /// <para><paramref name="mask"/>: the settle mask (R road, G settlement ground, B fields), S x S, x fastest.</para>
    /// </summary>
    public static void Shape(List<Line> lines, byte[] mask, bool[] wet, int S, double spacing, double half)
    {
        _lake = LakeZone(wet, S, spacing);
        bool InLake(float x, float z)
        {
            int gx = (int)MathF.Round((float)((x + half) / spacing)), gz = (int)MathF.Round((float)((z + half) / spacing));
            return gx >= 0 && gz >= 0 && gx < S && gz < S && _lake[gz * S + gx];
        }
        foreach (var L in lines)
        {
            int n = L.X.Length;
            var w = new float[n]; var cap = new float[n]; var ford = new float[n];
            for (int i = 0; i < n; i++)
            {
                float gen = L.W[i] / 1.4f;                                   // (Load scaled it 1.4x)
                float m = i * 2f;
                float vary = 1 + .24f * Noise(L.Id, m, 140, 1) + .08f * Noise(L.Id, m, 45, 2);
                w[i] = Math.Clamp(8 + (gen - 4) * 3.4f, 8, 42) * vary;
                // Into a lake: the lake is the wide water there; the river keeps the generator's width.
                if (InLake(L.X[i], L.Z[i])) w[i] = MathF.Max(5, gen * 1.4f);
                // Room: walk out both sides; stop short of settlement ground and fields; roads make a ford.
                int a = Math.Max(0, i - 2), b = Math.Min(n - 1, i + 2);
                float tx = L.X[b] - L.X[a], tz = L.Z[b] - L.Z[a], tl = MathF.Max(.01f, MathF.Sqrt(tx * tx + tz * tz));
                float nx = -tz / tl, nz = tx / tl;
                cap[i] = 99;
                for (float e = 0; e <= w[i] / 2 + 8; e += 2)
                    foreach (float sd in new[] { -1f, 1f })
                    {
                        int gx = (int)MathF.Round((float)((L.X[i] + nx * e * sd + half) / spacing)), gz = (int)MathF.Round((float)((L.Z[i] + nz * e * sd + half) / spacing));
                        if (gx < 0 || gz < 0 || gx >= S || gz >= S) continue;
                        int k = (gz * S + gx) * 3;
                        if (mask[k] > 60 && e < w[i] / 2 + 4) ford[i] = 1;
                        if (mask[k + 1] > 60 || mask[k + 2] > 60) cap[i] = MathF.Min(cap[i], e - 5);
                    }
            }
            // Fords spread a little along the river (a crossing is a shallow stretch, not a step).
            var f = new float[n];
            for (int i = 0; i < n; i++) for (int j = Math.Max(0, i - 6); j <= Math.Min(n - 1, i + 6); j++) f[i] = MathF.Max(f[i], ford[j] * (1 - MathF.Abs(i - j) / 7f));
            // Smooth the width, then hold it to the room it has (half-width at least 3.5 m).
            for (int i = 0; i < n; i++)
            {
                float sum = 0; int c = 0;
                for (int j = Math.Max(0, i - 8); j <= Math.Min(n - 1, i + 8); j++) { sum += w[j]; c++; }
                L.W[i] = MathF.Max(7, MathF.Min(sum / c, 2 * MathF.Max(3.5f, cap[i])));
                float deep = 1.3f + L.W[i] * .065f;
                L.D[i] = deep + (.55f - deep) * f[i];
            }
            // A spring (a start that isn't another river's end, nor the edge of the map) starts as a trickle and
            // widens over its first 60 m, instead of beginning as a 12 m wide wall of water.
            bool edge = MathF.Abs(L.X[0]) > half - 60 || MathF.Abs(L.Z[0]) > half - 60;
            bool joined = lines.Any(o => o != L && MathF.Abs(o.X[^1] - L.X[0]) < 8 && MathF.Abs(o.Z[^1] - L.Z[0]) < 8);
            if (!edge && !joined)
                for (int i = 0; i < Math.Min(n, 30); i++)
                {
                    float t = i / 29f, ease = t * t * (3 - 2 * t);
                    L.W[i] = 1.5f + (L.W[i] - 1.5f) * ease;
                    L.D[i] = .3f + (L.D[i] - .3f) * ease;
                }
            // Curvature over +-12 m, and a bank style that changes every ~100 m.
            var K = new float[n]; var B = new float[n];
            for (int i = 0; i < n; i++)
            {
                int a = Math.Max(0, i - 6), c = Math.Min(n - 1, i + 6);
                float ax = L.X[i] - L.X[a], az = L.Z[i] - L.Z[a], bx = L.X[c] - L.X[i], bz = L.Z[c] - L.Z[i];
                float la = MathF.Sqrt(ax * ax + az * az), lb = MathF.Sqrt(bx * bx + bz * bz);
                if (la < .1f || lb < .1f) continue;
                float turn = MathF.Atan2(ax * bz - az * bx, ax * bx + az * bz);
                K[i] = turn / ((la + lb) / 2);
                B[i] = Noise(L.Id, i * 2f, 100, 3);
            }
            L.K = K; L.B = B; L.F = f;
        }
        Settler.Say($"  rivers shaped: {lines.Sum(l => l.X.Length) * 2 / 1000.0:0.0} km, width {lines.Min(l => l.W.Min()):0}-{lines.Max(l => l.W.Max()):0} m, depth up to {lines.Max(l => l.D.Max()):0.0} m, {lines.Sum(l => l.F.Count(v => v > .9f)) * 2} m of fords");
    }

    /// <summary>Samples in or near a broad body of water (a lake: wet 12 m out in every direction, plus 16 m around
    /// that), as opposed to the thin stepped strips the generator leaves along its rivers.</summary>
    static bool[]? _lake;

    static bool[] LakeZone(bool[] wet, int S, double spacing)
    {
        int r = (int)Math.Round(12 / spacing), grow = (int)Math.Round(16 / spacing);
        var core = new bool[S * S];
        Parallel.For(r, S - r, z =>
        {
            for (int x = r; x < S - r; x++)
            {
                int k = z * S + x;
                if (!wet[k]) continue;
                bool all = true;
                for (int d = 0; d < 8 && all; d++)
                {
                    double a = d * Math.PI / 4;
                    int xx = x + (int)Math.Round(Math.Cos(a) * r), zz = z + (int)Math.Round(Math.Sin(a) * r);
                    all = wet[zz * S + xx];
                }
                core[k] = all;
            }
        });
        var zone = new bool[S * S];
        Parallel.For(0, S, z =>
        {
            for (int x = 0; x < S; x++)
            {
                if (!core[z * S + x]) continue;
                for (int j = Math.Max(0, z - grow); j <= Math.Min(S - 1, z + grow); j++)
                    for (int i = Math.Max(0, x - grow); i <= Math.Min(S - 1, x + grow); i++)
                        if ((i - x) * (i - x) + (j - z) * (j - z) <= grow * grow) zone[j * S + i] = true;
            }
        });
        return zone;
    }

    static float Lerp(float[] v, float at) { int i = Math.Min((int)at, v.Length - 2); float t = at - i; return v[i] + (v[i + 1] - v[i]) * t; }
    static float Smooth01(float x) { x = Math.Clamp(x, 0, 1); return x * x * (3 - 2 * x); }

    /// <summary>Carve the channels into H, set the water, write river_lines.json. S x S samples, (0,0) at -half.</summary>
    public static void Carve(string dir, List<Line> lines, float[] H, bool[] wet, float[] level, int S, double spacing, double half)
    {
        if (lines.Count == 0) { Settler.Say("  rivers: no rivers.json (run: WorldBaker rivers <recipe> <dir>)"); return; }
        var index = new Index(lines);
        float maxW = lines.Max(l => l.W.Max());
        float reach = maxW / 2 + MaxRiseWidth + Blend;
        bool shaped = lines.All(l => l.K.Length == l.X.Length);
        var lake = _lake ?? LakeZone(wet, S, spacing);
        int carved = 0, water = 0, dried = 0;
        Parallel.For(0, S, gz =>
        {
            for (int gx = 0; gx < S; gx++)
            {
                float x = (float)(gx * spacing - half), z = (float)(gz * spacing - half);
                if (!index.Nearest(x, z, reach, out int l, out float at, out float dist, out float side)) continue;
                var L = lines[l];
                float sf = Lerp(L.S, at), hw = Lerp(L.W, at) / 2, depth = Lerp(L.D, at);
                int k = gz * S + gx;
                // A lake the river runs into: its water and shore stay as they were (the river ends in it).
                if (lake[k]) continue;
                float h0 = H[k], h;
                // This bank's profile: how high it rises above the water and over how many metres.
                float riseH = .52f, riseW = 3, inner = 0, outer = 0, fordW = 0;
                if (shaped)
                {
                    float curve = Lerp(L.K, at), style = Lerp(L.B, at);
                    fordW = Lerp(L.F, at);
                    float bend = Smooth01((MathF.Abs(curve) * 30 - .15f) / .6f);          // radius under ~60 m: a real bend
                    inner = side * curve > 0 ? bend : 0; outer = side * curve < 0 ? bend : 0;
                    float rocky = Smooth01((style - .2f) / .4f) * (1 - bend), reedy = Smooth01((-style - .2f) / .4f) * (1 - bend);
                    float plain = MathF.Max(0, 1 - inner - outer - rocky - reedy);
                    // beach .25/9 m, cut bank 1.2-2.5/2.5 m, rocky step 1.1/2.5 m, reedy shelf .2/6 m, plain .52/3 m
                    riseH = inner * .25f + outer * (1.2f + 1.3f * bend) + rocky * 1.1f + reedy * .2f + plain * .52f;
                    riseW = inner * 9 + outer * 2.5f + rocky * 2.5f + reedy * 6 + plain * 3;
                    riseH += (.3f - riseH) * fordW; riseW += (6 - riseW) * fordW;
                    // A cut bank is the land itself: it doesn't build a levee above lower ground.
                    if (h0 > sf) riseH = MathF.Min(riseH, MathF.Max(.3f, h0 - sf));
                }
                if (dist > hw + riseW + Blend) continue;
                if (dist < hw)
                {
                    float u = dist / hw;
                    // River's rounded bed, its deepest part pushed toward the outside of a bend (shallows on the inside).
                    float shape = MathF.Pow(1 - u * u, .8f) * (1 - .65f * inner * u) * (1 + .2f * outer * u);
                    h = sf - .02f - depth * MathF.Min(1.15f, shape);
                    wet[k] = true; level[k] = sf;
                    Interlocked.Increment(ref water);
                }
                else
                {
                    float e = dist - hw;
                    float bankTop = sf - .02f + riseH * Smooth01(e / riseW);
                    if (e <= riseW) h = bankTop;
                    else
                    {
                        float w = Smooth01((e - riseW) / Blend);
                        h = bankTop + (h0 - bankTop) * w;
                    }
                    // The old stepped water near the river goes (never the sea or a lake well below/above it).
                    if (wet[k] && Math.Abs(level[k] - sf) < 6) { wet[k] = false; level[k] = float.NaN; Interlocked.Increment(ref dried); }
                }
                H[k] = h;
                Interlocked.Increment(ref carved);
            }
        });
        var outLines = lines.Select(L => new { id = L.Id, x = L.X, z = L.Z, s = L.S, w = L.W, d = L.D });
        File.WriteAllText(Path.Combine(dir, "river_lines.json"), JsonSerializer.Serialize(new { format = "deadrecon.riverlines/1", note = "every 2 m: x, z (game coords), s surface, w width, d depth (m)", lines = outLines }));
        Settler.Say($"  rivers: {lines.Count} lines, {lines.Sum(l => l.X.Length) * 2 / 1000.0:0.0} km; {carved} samples carved, {water} water, {dried} old water samples removed");
    }
}
