// Tach dien tich thua dat trong/ngoai ranh GPMB. Phan hinh hoc thuan (Planar) khong phu thuoc MicroStation.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Bentley.Interop.MicroStationDGN;
using D = System.Collections.Generic.Dictionary<string, object>;

namespace MstnMcp
{
    public struct V2 { public double X, Y; public V2(double x, double y) { X = x; Y = y; } }
    public class Face { public V2[] Pts; public double Area; public bool Done; public List<Face> Holes = new List<Face>(); public double Net { get { return Area - Holes.Sum(h => h.Area); } } public double x0, y0, x1, y1;
        public bool Has(V2 p) { return InRing(Pts, p) && !Holes.Any(h => InRing(h.Pts, p)); }
        public static bool InRing(V2[] r, V2 p) { bool c = false; for (int i = 0, j = r.Length - 1; i < r.Length; j = i++) if ((r[i].Y > p.Y) != (r[j].Y > p.Y) && p.X < (r[j].X - r[i].X) * (p.Y - r[i].Y) / (r[j].Y - r[i].Y) + r[i].X) c = !c; return c; }
        public void Box() { x0 = Pts.Min(p => p.X); x1 = Pts.Max(p => p.X); y0 = Pts.Min(p => p.Y); y1 = Pts.Max(p => p.Y); }
        // Diem nam trong mien: quet ngang, lay giua doan trong rong nhat
        public V2 Inner() { V2 best = Pts[0]; double bw = -1; foreach (double f in new[] { .5, .37, .63, .21, .79, .11, .89 }) { double y = y0 + (y1 - y0) * f; var xs = new List<double>(); foreach (V2[] r in new[] { Pts }.Concat(Holes.Select(h => h.Pts))) for (int i = 0, j = r.Length - 1; i < r.Length; j = i++) if ((r[i].Y > y) != (r[j].Y > y)) xs.Add((r[j].X - r[i].X) * (y - r[i].Y) / (r[j].Y - r[i].Y) + r[i].X); xs.Sort(); for (int i = 0; i + 1 < xs.Count; i += 2) if (xs[i + 1] - xs[i] > bw) { bw = xs[i + 1] - xs[i]; best = new V2((xs[i] + xs[i + 1]) / 2, y); } } return best; } }

    public static class Planar
    {
        public static List<Face> Faces(List<V2[]> lines, double tol)
        {
            // goc toa do cuc bo de giu do chinh xac voi toa do VN2000
            var all = lines.SelectMany(l => l); if (!all.Any()) return new List<Face>(); double ox = Math.Floor(all.Min(p => p.X)), oy = Math.Floor(all.Min(p => p.Y));
            var nodes = new List<V2>(); var grid = new Dictionary<long, List<int>>(); double cs = tol * 2;
            Func<double, double, int> node = (x, y) => { long gx = (long)Math.Floor(x / cs), gy = (long)Math.Floor(y / cs); List<int> b; for (long i = gx - 1; i <= gx + 1; i++) for (long j = gy - 1; j <= gy + 1; j++) if (grid.TryGetValue(i * 2000000011L + j, out b)) foreach (int k in b) if ((nodes[k].X - x) * (nodes[k].X - x) + (nodes[k].Y - y) * (nodes[k].Y - y) <= tol * tol) return k; nodes.Add(new V2(x, y)); long key = gx * 2000000011L + gy; if (!grid.TryGetValue(key, out b)) grid[key] = b = new List<int>(); b.Add(nodes.Count - 1); return nodes.Count - 1; };
            var seg = new List<double[]>(); foreach (V2[] l in lines) for (int i = 0; i + 1 < l.Length; i++) { double a = l[i].X - ox, b = l[i].Y - oy, c = l[i + 1].X - ox, d = l[i + 1].Y - oy; if (Math.Abs(a - c) + Math.Abs(b - d) > tol) seg.Add(new[] { a, b, c, d }); }
            seg = seg.OrderBy(s => Math.Min(s[0], s[2])).ToList(); int n = seg.Count; var cut = new List<double>[n]; for (int i = 0; i < n; i++) cut[i] = new List<double> { 0, 1 };
            for (int i = 0; i < n; i++)
            {
                double[] s = seg[i]; double mx = Math.Max(s[0], s[2]) + tol, lo = Math.Min(s[1], s[3]) - tol, hi = Math.Max(s[1], s[3]) + tol;
                for (int j = i + 1; j < n; j++)
                {
                    double[] t = seg[j]; if (Math.Min(t[0], t[2]) > mx) break; if (Math.Max(t[1], t[3]) < lo || Math.Min(t[1], t[3]) > hi) continue;
                    OnSeg(s, t[0], t[1], cut[i], tol); OnSeg(s, t[2], t[3], cut[i], tol); OnSeg(t, s[0], s[1], cut[j], tol); OnSeg(t, s[2], s[3], cut[j], tol);
                    double ax = s[2] - s[0], ay = s[3] - s[1], bx = t[2] - t[0], by = t[3] - t[1], den = ax * by - ay * bx; if (Math.Abs(den) < 1e-12) continue; double u = ((t[0] - s[0]) * by - (t[1] - s[1]) * bx) / den, v = ((t[0] - s[0]) * ay - (t[1] - s[1]) * ax) / den; if (u > 0 && u < 1 && v > 0 && v < 1) { cut[i].Add(u); cut[j].Add(v); }
                }
            }
            var adj = new Dictionary<int, HashSet<int>>(); Action<int, int> link = (a, b) => { HashSet<int> h; if (!adj.TryGetValue(a, out h)) adj[a] = h = new HashSet<int>(); h.Add(b); };
            for (int i = 0; i < n; i++) { double[] s = seg[i]; int pv = -1; foreach (double u in cut[i].OrderBy(x => x)) { int k = node(s[0] + (s[2] - s[0]) * u, s[1] + (s[3] - s[1]) * u); if (pv >= 0 && pv != k) { link(pv, k); link(k, pv); } pv = k; } }
            // bo canh cut (duong lua)
            var q = new Queue<int>(adj.Where(k => k.Value.Count == 1).Select(k => k.Key)); while (q.Count > 0) { int k = q.Dequeue(); if (adj[k].Count != 1) continue; int o = adj[k].First(); adj[k].Clear(); adj[o].Remove(k); if (adj[o].Count == 1) q.Enqueue(o); }
            var ord = adj.ToDictionary(k => k.Key, k => k.Value.OrderBy(m => Math.Atan2(nodes[m].Y - nodes[k.Key].Y, nodes[m].X - nodes[k.Key].X)).ToList());
            var seen = new HashSet<long>(); var pos = new List<Face>(); var neg = new List<Face>(); long M = nodes.Count;
            foreach (var kv in ord) foreach (int f in kv.Value)
                {
                    int a = kv.Key, b = f; if (seen.Contains(a * M + b)) continue; var ring = new List<V2>(); while (seen.Add(a * M + b)) { ring.Add(nodes[a]); var l = ord[b]; int i = l.IndexOf(a); int nx = l[(i - 1 + l.Count) % l.Count]; a = b; b = nx; }
                    double A = 0; for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++) A += ring[j].X * ring[i].Y - ring[i].X * ring[j].Y; A /= 2; if (Math.Abs(A) < tol * tol) continue; var fc = new Face { Pts = ring.ToArray(), Area = Math.Abs(A) }; fc.Box(); (A > 0 ? pos : neg).Add(fc);
                }
            // vanh ngoai cua cum tach roi = lo thung cua mien nho nhat chua no
            foreach (Face h in neg) { Face best = null; foreach (Face p in pos) if (p.Area > h.Area * (1 + 1e-9) && p.x0 <= h.x0 && p.x1 >= h.x1 && p.y0 <= h.y0 && p.y1 >= h.y1 && (best == null || p.Area < best.Area) && Face.InRing(p.Pts, h.Inner())) best = p; if (best != null) best.Holes.Add(h); }
            foreach (Face f in pos) { foreach (Face g in new[] { f }.Concat(f.Holes)) { if (g.Pts.Length > 0 && !g.Done) { g.Pts = g.Pts.Select(p => new V2(p.X + ox, p.Y + oy)).ToArray(); g.Box(); g.Done = true; } } }
            return pos;
        }
        // Tim cho trong cho hop chu w x h trong mien: nam tron trong mien, khong de len cac hop da co, cang xa bien va hop khac cang tot
        public static V2 PlaceBox(Face f, double w, double h, List<double[]> obs)
        {
            V2 best = f.Inner(); double bs = double.NegativeInfinity; double W = f.x1 - f.x0, H = f.y1 - f.y0; var near = obs.Where(o => o[0] < f.x1 + w && o[2] > f.x0 - w && o[1] < f.y1 + h && o[3] > f.y0 - h).ToList(); int nx = Math.Max(12, Math.Min(60, (int)(W / (w / 4)))), ny = Math.Max(12, Math.Min(60, (int)(H / (h / 3))));
            var edges = new List<V2[]> { f.Pts }.Concat(f.Holes.Select(q => q.Pts)).ToList(); var cand = new List<V2> { best }; for (int i = 0; i <= nx; i++) for (int j = 0; j <= ny; j++) cand.Add(new V2(f.x0 + W * i / nx, f.y0 + H * j / ny));
            foreach (V2 c in cand)
            {
                if (!f.Has(c)) continue; int outs = 0; for (int i = -1; i <= 1; i++) for (int j = -1; j <= 1; j++) if ((i != 0 || j != 0) && !f.Has(new V2(c.X + i * w / 2, c.Y + j * h / 2))) outs++;
                double ov = 0, gap = Math.Min(W, H); foreach (double[] o in near) { double ox = Math.Min(c.X + w / 2, o[2]) - Math.Max(c.X - w / 2, o[0]), oy = Math.Min(c.Y + h / 2, o[3]) - Math.Max(c.Y - h / 2, o[1]); if (ox > 0 && oy > 0) ov += ox * oy / (w * h); else gap = Math.Min(gap, Math.Max(-ox, -oy)); }
                double ed = double.MaxValue; foreach (V2[] r in edges) for (int i = 0, j = r.Length - 1; i < r.Length; j = i++) ed = Math.Min(ed, SegDist(c, r[j], r[i])); double sc = -ov * 100 - outs * 12 + Math.Min(ed, w) / w * 3 + Math.Min(gap, h) / h * 2; if (sc > bs) { bs = sc; best = c; }
            }
            return best;
        }
        static double SegDist(V2 p, V2 a, V2 b) { double dx = b.X - a.X, dy = b.Y - a.Y, L = dx * dx + dy * dy, t = L < 1e-18 ? 0 : Math.Max(0, Math.Min(1, ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / L)); double ex = a.X + t * dx - p.X, ey = a.Y + t * dy - p.Y; return Math.Sqrt(ex * ex + ey * ey); }
        static void OnSeg(double[] s, double x, double y, List<double> c, double tol) { double dx = s[2] - s[0], dy = s[3] - s[1], L2 = dx * dx + dy * dy, u = ((x - s[0]) * dx + (y - s[1]) * dy) / L2; if (u <= 0 || u >= 1) return; double ex = s[0] + u * dx - x, ey = s[1] + u * dy - y; if (ex * ex + ey * ey <= tol * tol) c.Add(u); }

        public class Split { public Face Parcel; public List<Face> In = new List<Face>(), Out = new List<Face>(); public double AIn, AOut; public List<int> Labels = new List<int>(); }
        public static List<Split> Run(List<V2[]> parcels, List<V2[]> bound, List<V2> labels, double tol, double maxArea)
        {
            var bf = Faces(bound, tol); if (bf.Count == 0) throw new ToolError("Các đường ranh không khép kín, không tạo được vùng."); var pf = Faces(parcels, tol); if (pf.Count == 0) throw new ToolError("Các đường thửa không tạo được vùng khép kín.");
            var res = pf.Select(f => new Split { Parcel = f }).ToList(); for (int i = 0; i < labels.Count; i++) { V2 p = labels[i]; Split s = Find(res, p); if (s != null) s.Labels.Add(i); }
            var use = res.Where(s => (labels.Count == 0 || s.Labels.Count > 0) && (maxArea <= 0 || s.Parcel.Net <= maxArea)).ToList();
            foreach (Face f in Faces(parcels.Concat(bound).ToList(), tol)) { V2 c = f.Inner(); Split s = Find(use, c); if (s == null) continue; if (bf.Any(b => c.X >= b.x0 && c.X <= b.x1 && c.Y >= b.y0 && c.Y <= b.y1 && Face.InRing(b.Pts, c))) { s.In.Add(f); s.AIn += f.Net; } else { s.Out.Add(f); s.AOut += f.Net; } }
            return use;
        }
        static Split Find(List<Split> l, V2 p) { Split b = null; foreach (Split s in l) { Face f = s.Parcel; if (p.X >= f.x0 && p.X <= f.x1 && p.Y >= f.y0 && p.Y <= f.y1 && (b == null || f.Area < b.Parcel.Area) && f.Has(p)) b = s; } return b; }
    }

    static partial class Api
    {
        static List<V2[]> Lines2(List<Element> els, double tol)
        {
            var r = new List<V2[]>(); foreach (Element e in els)
            {
                Point3d[] v = null; if (e.IsTextElement() || e.IsTextNodeElement() || e.IsDimensionElement()) continue; if (e.IsCellElement()) { r.AddRange(Lines2(List(e.AsCellElement().GetSubElements()), tol)); continue; }
                v = Try(() => Verts(e)) as Point3d[]; if (v == null || e.IsComplexElement()) v = Try(() => (Point3d[])e.ConstructVertexList(Math.Min(tol, 0.001))) as Point3d[]; if (v == null || v.Length < 2) continue; var l = v.Select(p => new V2(p.X, p.Y)).ToList(); if (e.IsClosedElement() && (Math.Abs(l[0].X - l[l.Count - 1].X) + Math.Abs(l[0].Y - l[l.Count - 1].Y)) > 1e-9) l.Add(l[0]); r.Add(l.ToArray());
            }
            return r;
        }
        static void ParcelTools()
        {
            T("split_parcels", Mode.Write, "GPMB: tính diện tích từng thửa nằm TRONG và NGOÀI ranh, ghi số diện tích và/hoặc tô màu. Dựng vùng khép kín từ nét vẽ nên đường thửa không cần là shape. Mặc định chỉ tính, không vẽ.", a =>
            {
                double tol = N(a, "tolerance", 0.01); Func<string, object> lv = k => new D { { "levels", a[k] }, { "types", new object[] { "Line", "LineString", "Shape", "Arc", "Curve", "ComplexString", "ComplexShape", "BsplineCurve" } } };
                var pl = Lines2(Scan((D)lv("parcel_levels"), 300000), tol); var bl = Lines2(Scan((D)lv("boundary_levels"), 300000), tol); var lab = new List<Element>(); if (Has(a, "label_levels")) lab = Scan(new D { { "levels", a["label_levels"] }, { "types", new object[] { "Text", "TextNode", "CellHeader" } } }, 100000);
                if (Has(a, "label_pattern")) { var rx = new Regex(S(a, "label_pattern")); lab = lab.Where(e => rx.IsMatch(LabelText(e))).ToList(); } var lp = lab.Select(e => { Range3d g = e.Range; return new V2((g.Low.X + g.High.X) / 2, (g.Low.Y + g.High.Y) / 2); }).ToList();
                var sp = Planar.Run(pl, bl, lp, tol, N(a, "max_area")); double mn = N(a, "min_part", 0.1); int dec = I(a, "decimals", 1); string ff = "F" + dec; double h = N(a, "text_height", 1); bool txt = B(a, "write_areas"), fin = Has(a, "fill_inside"), fout = Has(a, "fill_outside"); double ti = 0, to = 0; int cut = 0, g0 = 0; var rows = new List<D>(); if (txt || fin || fout) Key("mark");
                var old = Has(a, "color_levels") ? Fills(Scan(new D { { "levels", a["color_levels"] }, { "types", new object[] { "Shape", "ComplexShape", "Ellipse", "CellHeader" } } }, 100000), tol) : null; var rules = Arr(a, "fill_rules").Select(o => o as D).Where(o => o != null).ToList(); if (rules.Count > 0 && !(txt || fin || fout)) Key("mark"); var jobs = new List<KeyValuePair<Face, object>>();
                Action<Face, object> paint = (f, col) => { if (f.Net < mn) return; Element e = Shape(f.Pts.Select(p => Pt(p.X, p.Y)).ToArray(), MsdFillMode.Filled); e.Level = FindLevel(S(a, "fill_level", "MCP_TO_MAU"), true); e.Color = Color(col); e.AsClosedElement().FillColor = Color(col); if (Has(a, "transparency")) e.Transparency = N(a, "transparency"); try { e.DisplayPriority = -100; } catch (Exception) { } Model.AddElement(e); e.Redraw(); g0++; };
                Action<List<Face>, string> fill = (l, k) => { foreach (Face f in l) jobs.Add(new KeyValuePair<Face, object>(f, a[k])); };
                var boxes = new List<double[]>(); if (txt) foreach (Element e in Scan(new D { { "types", new object[] { "Text", "TextNode" } } }, 300000)) { try { Range3d g = e.Range; double m = (g.High.Y - g.Low.Y) * 0.18; boxes.Add(new[] { g.Low.X, g.Low.Y + m, g.High.X, g.High.Y - m }); } catch (Exception) { } }
                Action<List<Face>, double> put = (l, ar) => { if (ar < mn) return; Face f = l.OrderByDescending(x => x.Net).First(); string st = "(" + ar.ToString(ff, CultureInfo.InvariantCulture) + ")"; double bw = st.Length * h * 0.6, bh = h * 1.25; V2 c = Planar.PlaceBox(f, bw, bh, boxes); boxes.Add(new[] { c.X - bw / 2, c.Y - bh / 2, c.X + bw / 2, c.Y + bh / 2 }); D t = TArg(h, "CenterCenter", a); t["level"] = S(a, "area_level", "MCP_DIEN_TICH"); if (Has(a, "text_color")) t["color"] = a["text_color"]; PutText(st, Pt(c.X, c.Y), 0, t); };
                foreach (var s in sp)
                {
                    ti += s.AIn; to += s.AOut; bool two = s.AIn >= mn && s.AOut >= mn; if (two) cut++; if (fin) fill(s.In, "fill_inside"); if (fout) fill(s.Out, "fill_outside"); if (txt && (two || B(a, "write_all"))) { put(s.In, s.AIn); put(s.Out, s.AOut); }
                    V2 q = s.Parcel.Inner(); string lt = string.Join(" ", s.Labels.Select(i => LabelText(lab[i])).Distinct()); foreach (D ru in rules) { if (!Regex.IsMatch(lt, S(ru, "match", ".*"))) continue; string part = S(ru, "part", "all").ToLowerInvariant(); foreach (Face f in part == "inside" ? s.In : part == "outside" ? s.Out : new List<Face> { s.Parcel }) jobs.Add(new KeyValuePair<Face, object>(f, Get(ru, "color"))); break; }
                    var row = new D { { "label", lt }, { "area", Math.Round(s.Parcel.Net, dec) }, { "inside", Math.Round(s.AIn, dec) }, { "outside", Math.Round(s.AOut, dec) }, { "x", R(q.X) }, { "y", R(q.Y) } }; if (old != null) { var hit = old.Where(o => q.X >= o.Key.x0 && q.X <= o.Key.x1 && q.Y >= o.Key.y0 && q.Y <= o.Key.y1 && Face.InRing(o.Key.Pts, q)).OrderBy(o => o.Key.Area).FirstOrDefault(); row["fill_color"] = hit.Key == null ? null : (object)hit.Value; } rows.Add(row);
                }
                foreach (var jb in jobs.OrderByDescending(x => x.Key.Area)) paint(jb.Key, jb.Value); // manh nho ve sau de khong bi che
                if (Has(a, "csv_path")) Csv(S(a, "csv_path"), rows); return new D { { "parcels", sp.Count }, { "cut_by_boundary", cut }, { "total_inside", Math.Round(ti, dec) }, { "total_outside", Math.Round(to, dec) }, { "fills", g0 }, { "labels_read", lab.Count }, { "rows", rows.Take(I(a, "limit", 50)).ToArray() }, { "csv", S(a, "csv_path") } };
            }, "parcel_levels:strs!:Level đường thửa", "boundary_levels:strs!:Level ranh GPMB", "label_levels:strs:Level nhãn; chỉ xử lý vùng có nhãn", "label_pattern:str:Regex lọc nhãn, ví dụ số thửa", "tolerance:num:Mặc định 0.01", "max_area:num:Bỏ vùng lớn hơn", "min_part:num:Bỏ mảnh nhỏ hơn (mặc định 0.1)", "write_areas:bool:Ghi diện tích các thửa bị ranh cắt", "write_all:bool:Ghi cho mọi thửa", "text_height:num:Chữ tự tránh nhãn có sẵn", "text_color:any", "decimals:int:Mặc định 1", "area_level:str", "font:str", "fill_inside:any:Màu tô phần trong", "fill_outside:any:Màu tô phần ngoài", "fill_rules:objs:Tô theo nhãn: [{match: regex nhãn, color, part: all|inside|outside}], lấy luật khớp đầu tiên", "color_levels:strs:Level đang có mảng tô; trả thêm fill_color của từng thửa", "fill_level:str", "transparency:num", "csv_path:str", "limit:int");
        }
        // Cac mang to dang co: vong kin + mau to
        static List<KeyValuePair<Face, int>> Fills(List<Element> els, double tol)
        {
            var r = new List<KeyValuePair<Face, int>>(); foreach (Element e in els)
            {
                if (e.IsCellElement()) { r.AddRange(Fills(List(e.AsCellElement().GetSubElements()), tol)); continue; } if (!e.IsClosedElement()) continue; ClosedElement c = e.AsClosedElement(); object fl = Try(() => c.IsFilled); if (fl == null || !(bool)fl) continue;
                var ls = Lines2(new List<Element> { e }, tol); if (ls.Count == 0) continue; var f = new Face { Pts = ls[0], Area = Convert.ToDouble(Try(() => c.Area()) ?? 0.0) }; f.Box(); r.Add(new KeyValuePair<Face, int>(f, c.FillColor));
            }
            return r;
        }
        static string LabelText(Element e) { string t = TextOf(e); if (t != null) return t.Replace("\n", " "); if (e.IsCellElement()) return string.Join(" ", List(e.AsCellElement().GetSubElements()).Select(TextOf).Where(x => x != null)); return ""; }
    }
}
