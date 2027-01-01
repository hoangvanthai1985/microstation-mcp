// Cong cu: chu, kich thuoc, cell, tham chieu, du lieu, do dac, ha tang, khoi 3D, nang cao
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Bentley.Interop.MicroStationDGN;
using D = System.Collections.Generic.Dictionary<string, object>;

namespace MstnMcp
{
    static partial class Api
    {
        // ================= CHU + KICH THUOC + TAG =================
        static readonly string[] TXT = { "height:num:Chiều cao chữ (đơn vị chính)", "width:num", "font:str:Ví dụ Arial", "text_style:str", "justification:str:LeftTop, LeftCenter, LeftBottom, CenterTop, CenterCenter, CenterBottom, RightTop, RightCenter, RightBottom", "bold:bool", "italic:bool" };
        static void TextFmt(TextStyle t, D a)
        {
            if (Has(a, "font")) t.Font = Fnt(S(a, "font")); if (Has(a, "height")) { t.Height = N(a, "height"); t.Width = N(a, "width", N(a, "height")); } else if (Has(a, "width")) t.Width = N(a, "width");
            if (Has(a, "bold")) t.IsBold = B(a, "bold"); if (Has(a, "italic")) t.IsItalic = B(a, "italic");
            if (Has(a, "justification")) { MsdTextJustification j = En(S(a, "justification"), MsdTextJustification.LeftBottom); t.Justification = j; t.NodeJustification = j; }
        }
        static void CopyStyle(TextStyle f, TextStyle t) { try { t.Font = f.Font; } catch (COMException) { } t.Height = f.Height; t.Width = f.Width; t.IsBold = f.IsBold; t.IsItalic = f.IsItalic; t.Justification = f.Justification; t.NodeJustification = f.NodeJustification; }
        // Dat dinh dang vao text style hien hanh, tao chu, roi tra lai nhu cu
        static TOut WithText<TOut>(D a, Func<TOut> make)
        {
            Settings s = App.ActiveSettings; TextStyle t = s.TextStyle; double h = t.Height, w = t.Width; bool bo = t.IsBold, it = t.IsItalic; MsdTextJustification j = t.Justification, nj = t.NodeJustification; Bentley.Interop.MicroStationDGN.Font f = null; try { f = t.Font; } catch (COMException) { }
            /* khong doi kieu hien hanh vi API khong tra lai duoc kieu "none" */ if (Has(a, "text_style")) CopyStyle(File0.TextStyles[S(a, "text_style")], t);
            try { TextFmt(t, a); return make(); }
            finally { try { t = s.TextStyle; t.Height = h; t.Width = w; t.IsBold = bo; t.IsItalic = it; t.Justification = j; t.NodeJustification = nj; if (f != null) t.Font = f; } catch (COMException) { } }
        }
        static Element TextEl(string text, Point3d o, double ang, D a)
        {
            Matrix3d m = RotZ(ang); text = text.Replace("\r\n", "\n");
            return WithText(a, () =>
            {
                if (text.IndexOf('\n') < 0) { TextElement te = App.CreateTextElement1(null, text, ref o, ref m); if (Has(a, "text_style")) { te.TextStyle = File0.TextStyles[S(a, "text_style")]; TextFmt(te.TextStyle, a); } return (Element)te; }
                TextNodeElement n = App.CreateTextNodeElement1(null, ref o, ref m); foreach (string l in text.Split('\n')) n.AddTextLine(l.Length == 0 ? " " : l); return (Element)n;
            });
        }
        static D TArg(double h, string just, D src = null)
        {
            var d = new D { { "height", h }, { "justification", just } }; if (src != null) foreach (string k in new[] { "font", "text_style", "level", "color", "weight" }) if (Has(src, k)) d[k] = src[k]; return d;
        }
        static Element PutText(string s, Point3d o, double ang, D a) { Element e = TextEl(s, o, ang, a); Sym(e, a); Model.AddElement(e); e.Redraw(); return e; }

        static Element Dim(MsdDimType type, Point3d[] pts, double rot, D a)
        {
            Matrix3d m = RotZ(rot); DimensionElement d = App.CreateDimensionElement1(null, ref m, type); if (Has(a, "style")) d.DimensionStyle = File0.DimensionStyles[S(a, "style")];
            foreach (Point3d q in pts) { Point3d p = q; d.AddReferencePoint(Model, ref p); }
            if (Has(a, "text_height")) { DimensionStyle s = d.DimensionStyle; s.OverrideTextHeight = true; s.TextHeight = N(a, "text_height"); s.OverrideTextWidth = true; s.TextWidth = N(a, "text_height"); d.DimensionStyle = s; }
            if (Has(a, "dim_height")) d.DimHeight = N(a, "dim_height"); if (Has(a, "text")) typeof(DimensionElement).GetProperty("PrimaryText").SetValue(d, S(a, "text"), new object[] { 1, MsdDimTextField.Main }); return (Element)d;
        }
        static void Annotate()
        {
            T("place_text", Mode.Write, "Đặt chữ. Xuống dòng bằng \\n sẽ tạo text node nhiều dòng.", a => { Element e = PutText(S(a, "text"), P(a, "origin"), N(a, "angle"), a); return Info(e, false); }, Cat("text:str!", "origin:point!", "angle:num", TXT, SYM));
            T("edit_text", Mode.Write, "Sửa nội dung và/hoặc định dạng chữ.", a => Each(a, e =>
            {
                if (e.IsTextElement()) { TextElement t = e.AsTextElement(); if (Has(a, "text")) t.Text = S(a, "text"); TextFmt(t.TextStyle, a); }
                else if (e.IsTextNodeElement()) { TextNodeElement n = e.AsTextNodeElement(); if (!Has(a, "text")) throw new ToolError("Text node chỉ hỗ trợ sửa nội dung."); string[] ls = S(a, "text").Replace("\r", "").Split('\n'); while (n.TextLinesCount > ls.Length) n.DeleteTextLine(n.TextLinesCount); for (int i = 0; i < ls.Length; i++) if (i < n.TextLinesCount) n.set_TextLine(i + 1, ls[i]); else n.AddTextLine(ls[i]); }
                else throw new ToolError("Không phải chữ."); Save(e);
            }), Cat(SEL, "text:str:Nội dung mới", TXT));
            T("replace_text", Mode.Write, "Tìm và thay chữ trong toàn model (kể cả text node). Có thể dùng biểu thức chính quy.", a =>
            {
                string f = S(a, "find"), r = S(a, "replace", ""); bool rx = B(a, "regex"); var opt = B(a, "match_case") ? RegexOptions.None : RegexOptions.IgnoreCase; var re = new Regex(rx ? f : Regex.Escape(f), opt); if (!rx) r = r.Replace("$", "$$"); int n = 0; var smp = new List<object>(); bool dry = B(a, "dry_run");
                var flt = new D { { "types", new object[] { "Text", "TextNode" } } }; if (Has(a, "levels")) flt["levels"] = a["levels"];
                foreach (Element e in Scan(flt, 200000))
                {
                    if (e.IsTextElement()) { TextElement t = e.AsTextElement(); string o = t.Text, x = re.Replace(o, r); if (x == o) continue; n++; if (smp.Count < 20) smp.Add(new D { { "id", e.ID64.ToString() }, { "old", o }, { "new", x } }); if (!dry) { t.Text = x; Save(e); } }
                    else if (e.IsTextNodeElement()) { TextNodeElement t = e.AsTextNodeElement(); bool ch = false; for (int i = 1; i <= t.TextLinesCount; i++) { string o = t.get_TextLine(i), x = re.Replace(o, r); if (x != o) { ch = true; if (smp.Count < 20) smp.Add(new D { { "id", e.ID64.ToString() }, { "old", o }, { "new", x } }); if (!dry) t.set_TextLine(i, x); } } if (ch) { n++; if (!dry) Save(e); } }
                }
                return new D { { dry ? "would_change" : "changed", n }, { "samples", smp } };
            }, "find:str!", "replace:str!", "regex:bool", "match_case:bool", "levels:strs", "dry_run:bool:Chỉ xem trước");
            T("place_leader", Mode.Write, "Ghi chú có đường dẫn và mũi tên.", a =>
            {
                Point3d t = P(a, "target"), k = P(a, "elbow"); double h = N(a, "height", 2.5); bool rt = k.X >= t.X; Point3d en = Pt(k.X + (rt ? h : -h), k.Y, k.Z); var ids = new List<string>(); ids.Add((string)Add(Line(new[] { t, k, en }), a)["id"]);
                double L = Math.Max(Dist(t, k), 1e-9), ux = (k.X - t.X) / L, uy = (k.Y - t.Y) / L; Element ar = Shape(new[] { t, Pt(t.X + ux * h - uy * h * .17, t.Y + uy * h + ux * h * .17, t.Z), Pt(t.X + ux * h + uy * h * .17, t.Y + uy * h - ux * h * .17, t.Z) }, MsdFillMode.Filled); ids.Add((string)Add(ar, a)["id"]);
                ids.Add(PutText(S(a, "text"), Pt(en.X + (rt ? h * .4 : -h * .4), en.Y, en.Z), 0, TArg(h, rt ? "LeftCenter" : "RightCenter", a)).ID64.ToString()); return new D { { "ids", ids } };
            }, Cat("text:str!", "target:point!:Đầu mũi tên", "elbow:point!:Điểm gãy", "height:num:Cao chữ", "font:str", SYM));
            T("dim_linear", Mode.Write, "Ghi kích thước thẳng qua 2 hay nhiều điểm (chuỗi). mode: aligned, horizontal, vertical.", a =>
            {
                Point3d[] p = Pts(a, "points", 2); string m = S(a, "mode", "aligned").ToLowerInvariant(); double rot = m == "horizontal" ? 0 : m == "vertical" ? 90 : Deg(Math.Atan2(p[1].Y - p[0].Y, p[1].X - p[0].X)); return Info((Element)AddDim(Dim(MsdDimType.SizeArrow, p, rot, a), a), true);
            }, Cat("points:points!", "mode:str", "dim_height:num:Khoảng cách từ điểm đo tới đường kích thước", "text_height:num", "style:str", "text:str:Chữ thay thế, '*' là giá trị đo", SYM));
            T("dim_angle", Mode.Write, "Ghi kích thước góc tại đỉnh.", a => Info(AddDim(Dim(MsdDimType.AngleSize, new[] { P(a, "vertex"), P(a, "p1"), P(a, "p2") }, 0, a), a), true), Cat("vertex:point!", "p1:point!", "p2:point!", "dim_height:num", "text_height:num", "style:str", SYM));
            T("dim_radius", Mode.Write, "Ghi bán kính hoặc đường kính cho cung tròn, đường tròn.", a =>
            {
                Element e = ById(a["id"]); Point3d c; double r; if (e.IsArcElement()) { c = e.AsArcElement().CenterPoint; r = e.AsArcElement().PrimaryRadius; } else if (e.IsEllipseElement()) { c = e.AsEllipseElement().CenterPoint; r = e.AsEllipseElement().PrimaryRadius; } else throw new ToolError("Phần tử phải là cung hoặc đường tròn.");
                double t = Rad(N(a, "angle", 45)); Point3d p = Pt(c.X + r * Math.Cos(t), c.Y + r * Math.Sin(t), c.Z); double k = N(a, "text_distance", r * 1.3); Point3d q = Pt(c.X + k * Math.Cos(t), c.Y + k * Math.Sin(t), c.Z); return Info(AddDim(Dim(B(a, "diameter") ? MsdDimType.Diameter : MsdDimType.Radius, new[] { c, p, q }, 0, a), a), true);
            }, Cat("id:str!", "diameter:bool", "angle:num:Hướng đặt (độ)", "text_distance:num:Khoảng cách từ tâm tới chữ", "text_height:num", "style:str", SYM));
            T("dim_ordinate", Mode.Write, "Ghi kích thước toạ độ (ordinate) từ gốc.", a => Info(AddDim(Dim(MsdDimType.Ordinate, Pts(a, "points", 2), N(a, "angle"), a), a), true), Cat("points:points!:Điểm đầu là gốc", "angle:num", "dim_height:num", "text_height:num", "style:str", SYM));
            T("draw_table", Mode.Write, "Vẽ bảng bằng đường kẻ và chữ.", a => TableAt(P(a, "origin"), Arr(a, "rows").Select(r => ((System.Collections.IEnumerable)r).Cast<object>().Select(x => Convert.ToString(x, CultureInfo.InvariantCulture)).ToArray()).ToList(), a), Cat("origin:point!:Góc trên trái", "rows:rows!:Các hàng, hàng đầu là tiêu đề", "column_widths:nums", "text_height:num:Mặc định 2.5", "row_height:num", "title:str", "font:str", SYM));
            T("list_tag_sets", Mode.Read, "Liệt kê bộ tag và định nghĩa.", a => File0.TagSets.Cast<TagSet>().Select(s => new D { { "name", s.Name }, { "tags", s.TagDefinitions.Cast<TagDefinition>().Select(t => new D { { "name", t.Name }, { "type", t.TagType.ToString() }, { "prompt", t.Prompt }, { "default", Convert.ToString(Try(() => t.DefaultValue), CultureInfo.InvariantCulture) } }).ToArray() } }).ToArray());
            T("create_tag_set", Mode.Write, "Tạo bộ tag. Mỗi tag: {name, type: Character|LongInteger|Double, prompt, default}.", a =>
            {
                TagSet s = File0.TagSets.Add(S(a, "name")); foreach (object o in Arr(a, "tags")) { var t = (D)o; TagDefinition d = s.TagDefinitions.Add(S(t, "name"), En(S(t, "type"), MsdTagType.Character)); if (Has(t, "prompt")) d.Prompt = S(t, "prompt"); if (Has(t, "default")) d.DefaultValue = TagVal(d.TagType, t["default"]); } return "Đã tạo bộ tag " + s.Name;
            }, "name:str!", "tags:objs!");
            T("set_tags", Mode.Write, "Gắn hoặc cập nhật giá trị tag cho phần tử.", a =>
            {
                TagSet s = File0.TagSets[S(a, "tag_set")]; var v = a["values"] as D; if (v == null) throw new ToolError("values phải là object {ten_tag: gia_tri}.");
                return Each(a, e => { foreach (var kv in v) { TagDefinition d = s.TagDefinitions[kv.Key]; TagElement g = null; if (e.HasAnyTags) g = ((TagElement[])e.GetTags()).FirstOrDefault(x => x.TagSetName == s.Name && x.TagDefinitionName == kv.Key); if (g == null) g = e.AddTag(d); g.Value = TagVal(d.TagType, kv.Value); ((Element)g).Rewrite(); } });
            }, Cat(SEL, "tag_set:str!", "values:obj!"));
        }
        static Element AddDim(Element e, D a) { Sym(e, a); Model.AddElement(e); e.Redraw(); return e; }
        static object TagVal(MsdTagType t, object v) { if (t == MsdTagType.Double) return ToD(v); if (t == MsdTagType.LongInteger) return (int)ToD(v); if (t == MsdTagType.ShortInteger) return (short)ToD(v); return Convert.ToString(v, CultureInfo.InvariantCulture); }
        static object TableAt(Point3d o, List<string[]> rows, D a)
        {
            double h = N(a, "text_height", 2.5), rh = N(a, "row_height", h * 2); int nc = rows.Max(r => r.Length); if (rows.Count > 2000) throw new ToolError("Tối đa 2000 hàng."); double[] w = Arr(a, "column_widths").Select(ToD).ToArray();
            if (w.Length == 0) w = Enumerable.Range(0, nc).Select(c => rows.Max(r => c < r.Length ? r[c].Length : 0) * h * 0.95 + 2 * h).ToArray(); if (w.Length < nc) throw new ToolError("column_widths cần " + nc + " giá trị.");
            int g = App.UpdateGraphicGroupNumber(); double W = w.Take(nc).Sum(), H = rh * rows.Count; Action<Element> put = e => { Sym(e, a); e.GraphicGroup = g; Model.AddElement(e); e.Redraw(); };
            for (int i = 0; i <= rows.Count; i++) put(Line(new[] { Pt(o.X, o.Y - i * rh, o.Z), Pt(o.X + W, o.Y - i * rh, o.Z) })); double x = o.X; for (int c = 0; c <= nc; c++) { put(Line(new[] { Pt(x, o.Y, o.Z), Pt(x, o.Y - H, o.Z) })); if (c < nc) x += w[c]; }
            double num; for (int i = 0; i < rows.Count; i++) { x = o.X; for (int c = 0; c < nc; c++) { if (c < rows[i].Length && rows[i][c].Trim().Length > 0) { string s = rows[i][c]; string j = i == 0 ? "CenterCenter" : double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out num) ? "RightCenter" : "LeftCenter"; double px = j == "CenterCenter" ? x + w[c] / 2 : j == "RightCenter" ? x + w[c] - h * .6 : x + h * .6; put(TextEl(s, Pt(px, o.Y - (i + .5) * rh, o.Z), 0, TArg(h, j, a))); } x += w[c]; } }
            if (Has(a, "title")) put(TextEl(S(a, "title"), Pt(o.X + W / 2, o.Y + h, o.Z), 0, TArg(h * 1.3, "CenterBottom", a)));
            return new D { { "rows", rows.Count }, { "columns", nc }, { "width", R(W) }, { "height", R(H) }, { "graphic_group", g } };
        }

        // ================= CELL + THAM CHIEU + ANH =================
        static void CellsRefs()
        {
            T("attach_cell_library", Mode.Write, "Gắn thư viện cell (.cel/.dgnlib).", a => { App.AttachCellLibrary(S(a, "path"), MsdConversionMode.Always); return new D { { "library", App.AttachedCellLibrary.FullName } }; }, "path:str!");
            T("list_cells", Mode.Read, "Liệt kê cell trong thư viện đang gắn và shared cell trong file.", a => { var l = new List<D>(); bool sh = B(a, "include_shared", true); string warn = null; CellInformationEnumerator en; try { en = App.GetCellInformationEnumerator(sh, false); } catch (COMException) { if (!sh) throw; en = App.GetCellInformationEnumerator(false, false); warn = "Không đọc được shared cell của file, chỉ liệt kê thư viện."; } string p = S(a, "pattern", "*"); while (en.MoveNext() && l.Count < 2000) { CellInformation c = en.Current; if (Wild(c.Name, p)) l.Add(new D { { "name", c.Name }, { "description", c.Description }, { "shared", c.IsShared }, { "is_3d", c.Is3d } }); } return new D { { "library", App.IsCellLibraryAttached ? App.AttachedCellLibrary.FullName : null }, { "cells", l }, { "warning", warn } }; }, "pattern:str", "include_shared:bool");
            T("place_cell", Mode.Write, "Chèn cell tại một hay nhiều điểm.", a => Pts(a, "points").Select(q => { Point3d p = q; double s = N(a, "scale", 1); Point3d k = Pt(s, s, s); Matrix3d m = RotZ(N(a, "angle")); string n = S(a, "name"); Element e = B(a, "shared") ? (Element)App.CreateSharedCellElement2(n, ref p, ref k, B(a, "true_scale", true), ref m) : (Element)App.CreateCellElement2(n, ref p, ref k, B(a, "true_scale", true), ref m); return Add(e, a); }).ToArray(), Cat("name:str!", "points:points!", "scale:num", "angle:num", "shared:bool:Chèn dạng shared cell", "true_scale:bool", SYM));
            T("create_cell", Mode.Write, "Gộp phần tử thành cell. Mặc định thay phần tử gốc bằng cell; có thể lưu vào thư viện đang gắn.", a =>
            {
                var l = Pick(a); Point3d o = P(a, "origin"); Element[] c = l.Select(e => e.Clone()).ToArray(); CellElement k = (CellElement)Late("CreateCellElement1", S(a, "name"), c, o, false); D r = new D(); if (B(a, "add_to_library")) { App.AttachedCellLibrary.AddCell(k, S(a, "name"), S(a, "description", ""), false); r["library"] = App.AttachedCellLibrary.FullName; }
                if (B(a, "place", true)) { Element e = (Element)k; Model.AddElement(e); e.Redraw(); r["id"] = e.ID64.ToString(); if (B(a, "delete_source", true)) foreach (Element x in l) Model.RemoveElement(x); } return r;
            }, Cat(SEL, "name:str!", "origin:point!", "description:str", "place:bool", "delete_source:bool", "add_to_library:bool"));
            T("count_cells", Mode.Read, "Thống kê số lượng cell theo tên (tuỳ chọn tách theo level).", a =>
            {
                var f = new D { { "types", new object[] { "CellHeader", "SharedCell" } } }; if (Has(a, "levels")) f["levels"] = a["levels"]; if (Has(a, "cell_name")) f["cell_name"] = a["cell_name"]; bool bl = B(a, "by_level");
                return Scan(f, 200000).GroupBy(e => CellName(e) + (bl ? "\t" + Try(() => e.Level.Name) : "")).OrderByDescending(g => g.Count()).Select(g => { string[] k = g.Key.Split('\t'); var d = new D { { "cell", k[0] }, { "count", g.Count() } }; if (bl) d["level"] = k[1]; return d; }).ToArray();
            }, "cell_name:str", "levels:strs", "by_level:bool");
            T("replace_cells", Mode.Write, "Thay cell này bằng cell khác, giữ vị trí và góc.", a =>
            {
                string n = S(a, "new_name"); return Each(a, e => { Point3d o, s; Matrix3d m; bool sh = e.IsSharedCellElement(); if (sh) { SharedCellElement c = e.AsSharedCellElement(); o = c.Origin; m = c.Rotation; s = c.Scale; } else if (e.IsCellElement()) { CellElement c = e.AsCellElement(); o = c.Origin; m = c.Rotation; s = c.Scale; } else throw new ToolError("Không phải cell."); if (Has(a, "scale")) { double k = N(a, "scale"); s = Pt(k, k, k); } Element x = sh ? (Element)App.CreateSharedCellElement2(n, ref o, ref s, true, ref m) : (Element)App.CreateCellElement2(n, ref o, ref s, true, ref m); x.Level = e.Level; Model.AddElement(x); x.Redraw(); Model.RemoveElement(e); });
            }, Cat(SEL, "new_name:str!", "scale:num"));
            // --- reference ---
            T("list_references", Mode.Read, "Liệt kê bản vẽ tham chiếu của model hiện hành.", a => Model.Attachments.Cast<Attachment>().Select(RefInfo).ToArray());
            T("attach_reference", Mode.Write, "Gắn bản vẽ tham chiếu DGN/DWG, trùng toạ độ hoặc đặt theo tỷ lệ.", a =>
            {
                string p = S(a, "path") ?? File0.FullName, mn = S(a, "model", ""), ln = S(a, "logical_name", ""), ds = S(a, "description", ""); Attachment r; if (Has(a, "master_origin") || Has(a, "scale") || Has(a, "angle")) { Point3d m = P(a, "master_origin", Pt(0, 0)), o = P(a, "reference_origin", Pt(0, 0)); r = Model.Attachments.Add(p, mn, ln, ds, ref m, ref o, true, true); double k = N(a, "scale", 1); if (k != 1) r.ScaleUniform(ref m, k, true); if (Has(a, "angle")) r.Rotate(ref m, 0, 0, Rad(N(a, "angle")), 1); } else r = Model.Attachments.AddCoincident(p, mn, ln, ds, true);
                if (Has(a, "nest_level")) r.NestLevel = I(a, "nest_level"); r.Rewrite(); RedrawAll(); return RefInfo(r);
            }, "path:str:Bỏ trống = chính file hiện hành", "model:str:Tên model trong file tham chiếu", "logical_name:str", "description:str", "master_origin:point", "reference_origin:point", "scale:num", "angle:num", "nest_level:int");
            T("modify_reference", Mode.Write, "Bật/tắt hiển thị, snap, locate, in; di chuyển, tỷ lệ, đổi đường dẫn, nạp lại tham chiếu.", a =>
            {
                Attachment r = Ref(a); if (Has(a, "display")) r.DisplayFlag = B(a, "display"); if (Has(a, "snap")) r.ElementsSnappable = B(a, "snap"); if (Has(a, "locate")) r.ElementsLocatable = B(a, "locate"); if (Has(a, "nest_level")) r.NestLevel = I(a, "nest_level"); if (Has(a, "transparency")) r.Transparency = N(a, "transparency"); if (Has(a, "logical_name")) r.LogicalName = S(a, "logical_name");
                if (Has(a, "offset")) { Point3d d = P(a, "offset"); r.Move(ref d, true); } if (Has(a, "scale_by")) { Point3d o = r.MasterOrigin; r.ScaleUniform(ref o, N(a, "scale_by"), true); } r.Rewrite(); if (Has(a, "new_path")) r = r.Reattach(S(a, "new_path"), S(a, "new_model", r.AttachModelName)); RedrawAll(); return RefInfo(r);
            }, "reference:any!:Số thứ tự (từ 1) hoặc logical name", "display:bool", "snap:bool", "locate:bool", "nest_level:int", "transparency:num", "logical_name:str", "offset:point", "scale_by:num", "new_path:str", "new_model:str");
            T("detach_reference", Mode.Delete, "Gỡ tham chiếu.", a => { Model.Attachments.Remove(Ref(a)); RedrawAll(); return "Đã gỡ."; }, "reference:any!");
            T("find_in_reference", Mode.Read, "Đọc phần tử trong bản vẽ tham chiếu (không sửa được).", a => { Attachment r = Ref(a); string lv = S(a, "level"), tx = S(a, "text"); int lim = I(a, "limit", 100); var l = new List<D>(); ElementEnumerator en = r.Scan(); int n = 0; while (en.MoveNext() && l.Count < lim && n++ < 200000) { Element e = en.Current; if (!e.IsGraphical) continue; if (lv != null && !Wild(Convert.ToString(Try(() => e.Level.Name)), lv)) continue; if (tx != null && !ContainsCI(TextOf(e), tx)) continue; l.Add(Info(e, false)); } return new D { { "returned", l.Count }, { "elements", l } }; }, "reference:any!", "level:str", "text:str", "limit:int");
            // --- raster ---
            T("list_rasters", Mode.Read, "Liệt kê ảnh nền.", a => App.RasterManager.Rasters.Cast<Raster>().Select((r, i) => new D { { "index", i + 1 }, { "file", Try(() => r.RasterInformation.FullName) }, { "georeferenced", Try(() => r.RasterInformation.IsGeoreferenced) }, { "missing", Try(() => r.RasterInformation.IsFileMissing) } }).ToArray());
            T("attach_raster", Mode.Write, "Gắn ảnh nền (TIF, JPG, ECW, PNG, PDF...). Ảnh có toạ độ sẽ tự về đúng vị trí.", a => { Raster r = AttachRaster(S(a, "path")); if (B(a, "to_back", true)) Try(() => { App.RasterManager.Rasters.ChangeDisplayOrder(r, MsdRasterDisplayOrderCommand.ToBack); return null; }); RedrawAll(); return new D { { "file", r.RasterInformation.FullName }, { "georeferenced", Try(() => r.RasterInformation.IsGeoreferenced) }, { "invalid", Try(() => r.RasterInformation.IsFileInvalid) }, { "size_px", Try(() => { var x = r.RasterInformation.Extent; return new[] { R(x.X), R(x.Y) }; }) } }; }, "path:str!", "to_back:bool");
        }
        // Rasters.Attach qua COM bao "Unknown error" tren MicroStation 2025: dung key-in goc thay the
        static Raster AttachRaster(string path)
        {
            if (!File.Exists(path)) throw new ToolError("Không có file " + path);
            Rasters rs = App.RasterManager.Rasters; int n = rs.Count;
            try { return rs.Attach(path); } catch (COMException) { }
            if (rs.Count == n) App.CadInputQueue.SendKeyin("raster attach \"" + path + "\"");
            rs = App.RasterManager.Rasters; if (rs.Count <= n) throw new ToolError("MicroStation không gắn được ảnh: " + App.MessageCenter.StatusMessage);
            return rs[rs.Count];
        }
        static D RefInfo(Attachment r) { return new D { { "logical_name", r.LogicalName }, { "file", r.AttachName }, { "model", Try(() => r.AttachModelName) }, { "description", Try(() => r.LogicalDescription) }, { "display", Try(() => r.DisplayFlag) }, { "scale", Try(() => R(r.ScaleFactor)) }, { "nest_level", Try(() => r.NestLevel) }, { "missing_file", Try(() => r.IsMissingFile) }, { "missing_model", Try(() => r.IsMissingModel) } }; }
        static Attachment Ref(D a)
        {
            object v = a["reference"]; int i; Attachments l = Model.Attachments; if (int.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), out i)) { if (i < 1 || i > l.Count) throw new ToolError("Có " + l.Count + " tham chiếu, số " + i + " không hợp lệ."); return l[i]; }
            foreach (Attachment r in l) if (string.Equals(r.LogicalName, (string)v, StringComparison.OrdinalIgnoreCase) || string.Equals(Path.GetFileName(r.AttachName), (string)v, StringComparison.OrdinalIgnoreCase)) return r; throw new ToolError("Không có tham chiếu '" + v + "'.");
        }

        // ================= DU LIEU + DO DAC =================
        static void Data()
        {
            T("find_elements", Mode.Read, "Tìm phần tử theo bộ lọc, trả về ID và thông tin hình học.", a =>
            {
                var f = a.Where(k => k.Key != "limit" && k.Key != "offset" && k.Key != "detail").ToDictionary(k => k.Key, k => k.Value); int lim = Math.Min(I(a, "limit", 100), 5000), off = I(a, "offset"); var l = Scan(f, off + lim + 1); bool more = l.Count > off + lim; return new D { { "returned", Math.Max(0, Math.Min(lim, l.Count - off)) }, { "more", more }, { "elements", l.Skip(off).Take(lim).Select(e => Info(e, B(a, "detail"))).ToArray() } };
            }, Cat(FILTER, "limit:int:Mặc định 100", "offset:int:Bỏ qua n phần tử đầu", "detail:bool:Thêm màu, nét, khung bao..."));
            T("count_elements", Mode.Read, "Đếm phần tử theo loại và level.", a => { var l = Scan(a, 1000000); return new D { { "total", l.Count }, { "by_type", l.GroupBy(e => e.Type.ToString()).OrderByDescending(g => g.Count()).ToDictionary(g => g.Key, g => (object)g.Count()) }, { "by_level", l.GroupBy(e => Convert.ToString(Try(() => e.Level.Name))).OrderByDescending(g => g.Count()).ToDictionary(g => g.Key, g => (object)g.Count()) } }; }, FILTER);
            T("get_element", Mode.Read, "Chi tiết đầy đủ của các phần tử theo ID.", a => Arr(a, "ids").Select(i => Info(ById(i), true)).ToArray(), "ids:strs!");
            T("get_element_properties", Mode.Read, "Đọc mọi thuộc tính như bảng Properties, kể cả thuộc tính Item Type.", a =>
            {
                PropertyHandler h = App.CreatePropertyHandler(ById(a["id"])); string p = S(a, "pattern", "*"); var d = new D(); foreach (string s in (string[])h.GetAccessStrings()) if (Wild(s, p)) d[s] = Try(() => h.SelectByAccessString(s) ? h.GetDisplayString() : null); return d;
            }, "id:str!", "pattern:str:Lọc tên thuộc tính");
            T("set_element_property", Mode.Write, "Ghi một thuộc tính theo access string lấy từ get_element_properties.", a => { Element e = ById(a["id"]); PropertyHandler h = App.CreatePropertyHandler(e); if (!h.SelectByAccessString(S(a, "property"))) throw new ToolError("Không có thuộc tính này."); if (a["value"] is object[]) { Point3d p = ToPt(a["value"]); h.SetValueAsPoint3d(ref p); } else { object v = a["value"]; if (v is decimal) v = (double)(decimal)v; h.SetValue(ref v); } /* PropertyHandler da ghi thang vao file; Rewrite se de gia tri cu len */ Element e2 = ById(a["id"]); e2.Redraw(); PropertyHandler h2 = App.CreatePropertyHandler(e2); return new D { { "value", Try(() => h2.SelectByAccessString(S(a, "property")) ? h2.GetDisplayString() : null) } }; }, "id:str!", "property:str!", "value:any!");
            T("select_elements", Mode.Read, "Chọn (highlight) phần tử trong MicroStation để người dùng thấy.", a => { if (!B(a, "add")) Model.UnselectAllElements(); return Each(a, e => Model.SelectElement(e, true)); }, Cat(SEL, "add:bool:Thêm vào nhóm đang chọn"));
            T("clear_selection", Mode.Read, "Bỏ chọn tất cả.", a => { Model.UnselectAllElements(); return "Đã bỏ chọn."; });
            T("get_selection", Mode.Read, "Đọc các phần tử người dùng đang chọn.", a => { var l = List(Model.GetSelectedElements()); return new D { { "count", l.Count }, { "elements", l.Take(I(a, "limit", 100)).Select(e => Info(e, B(a, "detail"))).ToArray() } }; }, "limit:int", "detail:bool");
            T("set_fence", Mode.Read, "Đặt fence theo đa giác hoặc phần tử khép kín; clear=true để xoá.", a => { Fence f = File0.Fence; if (B(a, "clear")) { f.Undefine(); return "Đã xoá fence."; } if (Has(a, "element_id")) f.DefineFromElement(Vw(a), ById(a["element_id"])); else { Point3d[] p = Pts(a, "points", 2); if (p.Length == 2) p = new[] { p[0], Pt(p[1].X, p[0].Y, p[0].Z), p[1], Pt(p[0].X, p[1].Y, p[0].Z) }; f.DefineFromModelPoints(I(a, "view", 1), ref p); } f.Draw(); return "Đã đặt fence."; }, "points:points:2 góc hoặc đa giác", "element_id:str", "view:int", "clear:bool");
            T("measure", Mode.Read, "Đo: khoảng cách giữa 2 điểm, hoặc chiều dài, diện tích, chu vi, thể tích của phần tử (kèm tổng).", a =>
            {
                if (Has(a, "p1")) { Point3d p = P(a, "p1"), q = P(a, "p2"); double az = Deg(Math.Atan2(q.X - p.X, q.Y - p.Y)); return new D { { "distance", R(Dist(p, q)) }, { "distance_xy", R(Math.Sqrt((p.X - q.X) * (p.X - q.X) + (p.Y - q.Y) * (p.Y - q.Y))) }, { "delta", O(Pt(q.X - p.X, q.Y - p.Y, q.Z - p.Z)) }, { "azimuth_deg", R(az < 0 ? az + 360 : az) } }; }
                double L = 0, A = 0, V = 0; var l = new List<D>(); foreach (Element e in Pick(a)) { var d = Brief(e); object x = Try(() => Len(e)); if (x != null) { L += (double)x; d["length"] = R((double)x); } if (e.IsClosedElement()) { object s = Try(() => e.AsClosedElement().Area()); if (s != null) { A += (double)s; d["area"] = R((double)s); d["centroid"] = Try(() => O(e.AsClosedElement().Centroid())); } } if (e.IsSmartSolidElement) { object v = Try(() => e.AsSmartSolidElement.ComputeVolume()); if (v != null) { V += (double)v; d["volume"] = R((double)v); } } if (l.Count < 200) l.Add(d); }
                return new D { { "total_length", R(L) }, { "total_area", R(A) }, { "total_volume", R(V) }, { "elements", l } };
            }, Cat("p1:point", "p2:point", SEL));
            T("intersections", Mode.Read, "Tìm giao điểm giữa 2 phần tử.", a => { Matrix3d m = RotZ(0); Element x = ById(a["id1"]), y = ById(a["id2"]); if (!x.IsIntersectableElement()) throw new ToolError("Phần tử 1 không hỗ trợ tìm giao điểm."); return ((Point3d[])x.AsIntersectableElement().GetIntersectionPoints(y, ref m)).Select(O).ToArray(); }, "id1:str!", "id2:str!");
            T("project_point", Mode.Read, "Chiếu vuông góc điểm lên đường: chân vuông góc, khoảng cách, lý trình tính từ đầu đường.", a => { Matrix3d m = RotZ(0); Element e = ById(a["id"]); if (!e.IsIntersectableElement()) throw new ToolError("Phần tử không hỗ trợ chiếu điểm."); return Pts(a, "points").Select(q => { Point3d p = q, r = ProjPt(e, ref p, ref m); return new D { { "point", O(q) }, { "foot", O(r) }, { "offset", R(Dist(q, r)) }, { "station", Try(() => R(e.AsChainableElement().DistanceAtPoint(ref r))) } }; }).ToArray(); }, "id:str!", "points:points!");
            T("quantity_report", Mode.Write, "Bảng khối lượng theo level (hoặc theo level + màu): số lượng, tổng dài, tổng diện tích. Có thể xuất CSV.", a =>
            {
                bool bc = B(a, "by_color"); var f = a.Where(k => k.Key != "by_color" && k.Key != "csv_path").ToDictionary(k => k.Key, k => k.Value); var rows = Scan(f, 1000000).GroupBy(e => Convert.ToString(Try(() => e.Level.Name)) + (bc ? "\t" + e.Color : "")).OrderBy(g => g.Key).Select(g => { string[] k = g.Key.Split('\t'); double L = 0, A = 0; int no = 0, nc = 0; foreach (Element e in g) { if (e.IsClosedElement()) { object x = Try(() => e.AsClosedElement().Area()); if (x != null) { A += (double)x; nc++; } } else { object x = Try(() => Len(e)); if (x != null) { L += (double)x; no++; } } } var d = new D { { "level", k[0] } }; if (bc) d["color"] = k[1]; d["count"] = g.Count(); d["open_count"] = no; d["length"] = R(L); d["closed_count"] = nc; d["area"] = R(A); return d; }).ToList();
                if (Has(a, "csv_path")) Csv(S(a, "csv_path"), rows); return new D { { "unit", Try(() => Model.get_MasterUnit().Label) }, { "note", "length chỉ cộng đường hở; area chỉ cộng hình khép kín" }, { "rows", rows }, { "csv", S(a, "csv_path") } };
            }, Cat(FILTER, "by_color:bool", "csv_path:str"));
            T("export_elements_csv", Mode.Write, "Xuất danh sách phần tử ra CSV mở được bằng Excel.", a =>
            {
                var rows = Pick(a).Select(e => { D i = Info(e, true); var d = new D(); foreach (string k in new[] { "id", "type", "level", "color", "weight", "line_style", "text", "cell", "length", "area", "radius" }) d[k] = i.ContainsKey(k) ? i[k] : null; double[] o = i.ContainsKey("origin") ? i["origin"] as double[] : i.ContainsKey("center") ? i["center"] as double[] : null; if (o == null && i.ContainsKey("vertices")) o = ((double[][])i["vertices"])[0]; d["x"] = o == null ? null : (object)o[0]; d["y"] = o == null ? null : (object)o[1]; d["z"] = o == null ? null : (object)o[2]; return d; }).ToList(); Csv(S(a, "path"), rows, B(a, "overwrite")); return new D { { "rows", rows.Count }, { "path", S(a, "path") } };
            }, Cat("path:str!", SEL, "overwrite:bool"));
            // --- item types ---
            T("list_item_types", Mode.Read, "Đọc một thư viện Item Type: các item và thuộc tính.", a => { ItemTypeLibrary l = Lib(S(a, "library")); var r = new List<D>(); ItemType t = null; for (int i = 0; i < 1000; i++) { try { t = t == null ? l.Find("*") : l.Find("*", t); } catch (COMException) { break; } if (t == null) break; var ps = new List<D>(); ItemTypeProperty p = null; for (int j = 0; j < 1000; j++) { try { p = p == null ? t.Find("*") : t.Find("*", p); } catch (COMException) { break; } if (p == null) break; ps.Add(new D { { "name", p.PropertyName }, { "type", p.PropertyType.ToString().Replace("PropertyType", "") } }); } r.Add(new D { { "item", t.ItemTypeName }, { "properties", ps } }); } return r; }, "library:str!");
            T("create_item_type", Mode.Write, "Tạo Item Type (thuộc tính tuỳ biến) trong thư viện; tự tạo thư viện nếu chưa có. properties: [{name, type: String|Double|Integer|Boolean|DateTime|Point, default}].", a =>
            {
                ItemTypeLibraries ls = File0.ItemTypeLibraries; ItemTypeLibrary l = null; try { l = ls.FindByName(S(a, "library")); } catch (COMException) { } if (l == null) l = ls.CreateLib(S(a, "library")); ItemType t = null; try { t = l.GetItemTypeByName(S(a, "item")); } catch (COMException) { } if (t == null) t = l.AddItemType(S(a, "item"));
                foreach (object o in Arr(a, "properties")) { var p = (D)o; ItemTypeProperty q = t.AddProperty(S(p, "name"), En("PropertyType" + S(p, "type", "String"), ItemTypePropertyType.PropertyTypeString)); if (Has(p, "default")) { object v = p["default"]; if (v is decimal) v = (double)(decimal)v; q.SetDefaultValue(ref v); } } l.Write(); return "Đã tạo item " + S(a, "item");
            }, "library:str!", "item:str!", "properties:objs!");
            T("set_item", Mode.Write, "Gắn Item Type vào phần tử và ghi giá trị thuộc tính.", a => { ItemType t = Lib(S(a, "library")).GetItemTypeByName(S(a, "item")); var v = Get(a, "values") as D ?? new D(); return Each(a, e => { ItemTypePropertyHandler h = null; try { h = t.FindItem(e); } catch (COMException) { } if (h == null) h = t.AttachItem(e); foreach (var kv in v) { object x = kv.Value; if (x is decimal) x = (double)(decimal)x; if (!h.SetPropertyValue(kv.Key, ref x)) throw new ToolError("Không ghi được thuộc tính " + kv.Key); } }); }, Cat(SEL, "library:str!", "item:str!", "values:obj"));
            T("get_items", Mode.Read, "Đọc giá trị một Item Type trên nhiều phần tử.", a => { ItemType t = Lib(S(a, "library")).GetItemTypeByName(S(a, "item")); string[] ps = Strs(a, "properties"); return Pick(a).Select(e => { ItemTypePropertyHandler h = null; try { h = t.FindItem(e); } catch (COMException) { } if (h == null) return null; var d = Brief(e); foreach (string p in ps) d[p] = Convert.ToString(Try(() => h.GetPropertyValue(p)), CultureInfo.InvariantCulture); return d; }).Where(x => x != null).ToArray(); }, Cat(SEL, "library:str!", "item:str!", "properties:strs!"));
            T("detach_item", Mode.Delete, "Gỡ Item Type khỏi phần tử.", a => { ItemType t = Lib(S(a, "library")).GetItemTypeByName(S(a, "item")); return Each(a, e => t.DetachItem(e)); }, Cat(SEL, "library:str!", "item:str!"));
            T("create_named_group", Mode.Write, "Tạo named group từ phần tử.", a => { NamedGroupElement g = Model.AddNewNamedGroup(S(a, "name"), S(a, "description", "")); D r = Each(a, e => g.AddMember(e)); ((Element)g).Rewrite(); return r; }, Cat(SEL, "name:str!", "description:str"));
            T("get_named_group", Mode.Read, "Đọc thành viên của named group.", a => { NamedGroupElement g = Model.GetNamedGroup(S(a, "name")); if (g == null) throw new ToolError("Không có named group này."); if (B(a, "select")) g.SelectElements(); return List(g.GetElements(false)).Select(e => Info(e, false)).ToArray(); }, "name:str!", "select:bool");
        }
        static Point3d ProjPt(Element e, ref Point3d p, ref Matrix3d m) { return e.AsIntersectableElement().ProjectPointOnPerpendicular(ref p, ref m); }
        static ItemTypeLibrary Lib(string n) { ItemTypeLibrary l = null; try { l = File0.ItemTypeLibraries.FindByName(n); } catch (COMException) { } if (l == null) throw new ToolError("Không có thư viện Item Type '" + n + "'."); return l; }
        static void Csv(string path, List<D> rows, bool over = false)
        {
            if (File.Exists(path) && !over) throw new ToolError("File đã tồn tại: " + path + ". Chọn tên khác."); if (rows.Count == 0) throw new ToolError("Không có dữ liệu để xuất.");
            Func<object, string> q = v => { string s = Convert.ToString(v, CultureInfo.InvariantCulture) ?? ""; if (v is string && s.Length > 0 && "=+-@".IndexOf(s[0]) >= 0) { double z; if (!double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out z)) s = "'" + s; } return s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s; };
            var sb = new StringBuilder(); sb.AppendLine(string.Join(",", rows[0].Keys)); foreach (D r in rows) sb.AppendLine(string.Join(",", r.Values.Select(q))); File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
        }

        // ================= HA TANG / TRAC DIA =================
        public static string Km(double s, int dec) { double t = Math.Round(Math.Abs(s), dec); long k = (long)Math.Floor(t / 1000); double m = t - k * 1000; return (s < 0 ? "-" : "") + "Km" + k + "+" + m.ToString((dec > 0 ? "000." + new string('0', dec) : "000"), CultureInfo.InvariantCulture); }
        public static List<string[]> ReadCsv(string text)
        {
            var res = new List<string[]>(); foreach (string raw in text.Replace("\r", "").Split('\n')) { string s = raw.Trim(); if (s.Length == 0 || s.StartsWith("#")) continue; char sep = s.IndexOf(';') >= 0 ? ';' : s.IndexOf('\t') >= 0 ? '\t' : s.IndexOf(',') >= 0 ? ',' : ' '; var f = new List<string>(); var sb = new StringBuilder(); bool qu = false; foreach (char c in s) { if (c == '"') qu = !qu; else if (c == sep && !qu) { if (sep != ' ' || sb.Length > 0) f.Add(sb.ToString().Trim()); sb.Length = 0; } else sb.Append(c); } if (sb.Length > 0 || sep != ' ') f.Add(sb.ToString().Trim()); res.Add(f.ToArray()); } return res;
        }
        static double? Num(string s) { double v; if (s == null) return null; if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return v; if (s.IndexOf('.') < 0 && double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return v; return null; }
        static void Civil()
        {
            T("import_points", Mode.Write, "Nhập điểm đo từ file CSV/TXT, vẽ ký hiệu, ghi tên/cao độ/mã. order cho biết thứ tự cột: P=tên, X=Đông(E), Y=Bắc(N), Z=cao độ, D=mã, _=bỏ qua. File khảo sát VN thường là 'PYXZD' (Bắc trước Đông).", a =>
            {
                string od = S(a, "order", "PXYZD").ToUpperInvariant(); if (od.IndexOf('X') < 0 || od.IndexOf('Y') < 0) throw new ToolError("order phải có X và Y."); double h = N(a, "text_height", 1); int ok = 0, bad = 0; bool dz = Model.Is3D; string[] lab = Has(a, "labels") ? Strs(a, "labels") : new[] { "name", "z" }; string cell = S(a, "cell"); double x0 = 1e300, y0 = 1e300, x1 = -1e300, y1 = -1e300;
                var rows = ReadCsv(File.ReadAllText(S(a, "path"))); if (B(a, "dry_run")) return new D { { "rows", rows.Count }, { "preview", rows.Take(10).ToArray() } }; if (rows.Count > 50000) throw new ToolError("Quá 50.000 điểm."); string lp = S(a, "level_prefix", "DIEM_");
                foreach (string[] r in rows)
                {
                    Func<char, string> g = c => { int i = od.IndexOf(c); return i >= 0 && i < r.Length ? r[i] : null; }; double? x = Num(g('X')), y = Num(g('Y')), z = Num(g('Z')); if (x == null || y == null) { bad++; continue; } Point3d p = Pt(x.Value, y.Value, dz && z != null ? z.Value : 0); x0 = Math.Min(x0, p.X); y0 = Math.Min(y0, p.Y); x1 = Math.Max(x1, p.X); y1 = Math.Max(y1, p.Y);
                    if (cell != null) { Point3d k = Pt(1, 1, 1); Matrix3d m = RotZ(0); Element e = (Element)App.CreateCellElement2(cell, ref p, ref k, true, ref m); e.Level = FindLevel(lp + "KYHIEU", true); Model.AddElement(e); } else { Element e = Line(new[] { p, p }); e.Level = FindLevel(lp + "KYHIEU", true); e.LineWeight = 5; Model.AddElement(e); }
                    Action<string, string, double, double> put = (s, l, ox, oy) => { if (string.IsNullOrEmpty(s)) return; D ta = TArg(h, "LeftBottom", a); ta["level"] = lp + l; PutText(s, Pt(p.X + ox, p.Y + oy, p.Z), 0, ta); }; if (lab.Contains("name")) put(g('P'), "TEN", h * .4, h * .3); if (lab.Contains("z") && z != null) put(z.Value.ToString("F" + I(a, "decimals", 2), CultureInfo.InvariantCulture), "CAODO", h * .4, -h * 1.3); if (lab.Contains("code")) put(g('D'), "MA", h * .4, -h * 2.8); ok++;
                }
                RedrawAll(); return new D { { "imported", ok }, { "skipped", bad }, { "range", ok == 0 ? null : new[] { new[] { x0, y0 }, new[] { x1, y1 } } } };
            }, "path:str!", "order:str:Mặc định PXYZD", "text_height:num", "decimals:int:Số lẻ cao độ", "labels:strs:name, z, code", "cell:str:Cell ký hiệu điểm", "level_prefix:str:Mặc định DIEM_", "font:str", "dry_run:bool:Chỉ xem trước 10 dòng");
            T("export_points", Mode.Write, "Xuất toạ độ (đỉnh đường, gốc cell, gốc chữ, tâm tròn) ra CSV theo thứ tự STT, X(Đông), Y(Bắc), Z.", a =>
            {
                var rows = new List<D>(); int n = I(a, "start_number", 1); string px = S(a, "prefix", ""); foreach (Element e in Pick(a)) foreach (Point3d p in PtsOf(e)) rows.Add(new D { { "name", px + n++ }, { "x_east", R(p.X) }, { "y_north", R(p.Y) }, { "z", R(p.Z) }, { "level", Try(() => e.Level.Name) }, { "text", TextOf(e) } }); Csv(S(a, "path"), rows, B(a, "overwrite")); return new D { { "points", rows.Count }, { "path", S(a, "path") } };
            }, Cat("path:str!", SEL, "prefix:str", "start_number:int", "overwrite:bool"));
            T("coordinate_table", Mode.Write, "Đánh số các đỉnh và vẽ bảng toạ độ ranh giới (tên, X Bắc, Y Đông, cạnh).", a =>
            {
                Element e = ById(a["id"]); Point3d[] v = PtsOf(e); bool cl = e.IsClosedElement(); if (cl && v.Length > 1 && Dist(v[0], v[v.Length - 1]) < 1e-9) v = v.Take(v.Length - 1).ToArray(); double h = N(a, "text_height", 2.5); string px = S(a, "prefix", "M"), f = "F" + I(a, "decimals", 3); var ic = CultureInfo.InvariantCulture; var rows = new List<string[]> { new[] { "Tên điểm", "X (m)", "Y (m)", "Cạnh (m)" } }; double r = N(a, "marker_radius", h * .3); double cx = v.Average(p => p.X), cy = v.Average(p => p.Y);
                for (int i = 0; i < v.Length; i++) { bool ls = i == v.Length - 1; string d = ls && !cl ? "" : Dist(v[i], v[(i + 1) % v.Length]).ToString("F2", ic); rows.Add(new[] { px + (i + 1), v[i].Y.ToString(f, ic), v[i].X.ToString(f, ic), d }); Point3d c = v[i]; Matrix3d m = RotZ(0); Add((Element)App.CreateEllipseElement2(null, ref c, r, r, ref m, MsdFillMode.NotFilled), a); double L = Math.Max(1e-9, Math.Sqrt((c.X - cx) * (c.X - cx) + (c.Y - cy) * (c.Y - cy))); PutText(px + (i + 1), Pt(c.X + (c.X - cx) / L * h * 1.5, c.Y + (c.Y - cy) / L * h * 1.5, c.Z), 0, TArg(h, "CenterCenter", a)); }
                D t = (D)TableAt(P(a, "table_origin"), rows, Merge(a, "title", S(a, "title", "BẢNG TOẠ ĐỘ"))); if (cl) t["area"] = R(e.AsClosedElement().Area()); return t;
            }, Cat("id:str!:ID đường ranh", "table_origin:point!:Góc trên trái bảng", "prefix:str:Mặc định M", "text_height:num", "decimals:int", "marker_radius:num", "title:str", "font:str", SYM));
            T("station_along", Mode.Write, "Rải cọc/lý trình dọc tim tuyến theo khoảng cách đều và/hoặc lý trình cho trước: vạch cọc, nhãn Km, trả về toạ độ và phương vị.", a =>
            {
                Element e = ById(a["id"]); if (!e.IsChainableElement()) throw new ToolError("Phần tử phải là đường."); ChainableElement c = e.AsChainableElement(); double L = c.Length, s0 = N(a, "start_station"), iv = N(a, "interval"), h = N(a, "text_height", 2.5), tk = N(a, "tick", h * 2); int dec = I(a, "decimals", 2); bool draw = B(a, "draw", true); var st = new SortedSet<double>();
                if (iv > 0) { if (L / iv > 5000) throw new ToolError("Quá nhiều cọc."); st.Add(0); for (double x = Math.Ceiling((s0 + 1e-6) / iv) * iv - s0; x < L - 1e-6; x += iv) st.Add(x); st.Add(L); } foreach (double x in Arr(a, "stations").Select(ToD)) if (x - s0 >= -1e-6 && x - s0 <= L + 1e-6) st.Add(Math.Max(0, Math.Min(L, x - s0))); if (st.Count == 0) throw new ToolError("Cần interval hoặc stations.");
                var res = new List<D>(); foreach (double x in st)
                {
                    Point3d p = c.PointAtDistance(x), q0 = c.PointAtDistance(Math.Max(0, x - L * 1e-5)), q1 = c.PointAtDistance(Math.Min(L, x + L * 1e-5)); double t = Math.Atan2(q1.Y - q0.Y, q1.X - q0.X), nx = -Math.Sin(t), ny = Math.Cos(t); string lb = Km(s0 + x, dec);
                    if (draw) { Add(Line(new[] { Pt(p.X - nx * tk / 2, p.Y - ny * tk / 2, p.Z), Pt(p.X + nx * tk / 2, p.Y + ny * tk / 2, p.Z) }), a); double an = Deg(t) + 90; bool fl = Math.Cos(Rad(an)) < -1e-9; PutText(lb, Pt(p.X + nx * (tk / 2 + h * .5), p.Y + ny * (tk / 2 + h * .5), p.Z), fl ? an - 180 : an, TArg(h, fl ? "RightCenter" : "LeftCenter", a)); }
                    double az = 90 - Deg(t); az = ((az % 360) + 360) % 360; res.Add(new D { { "station", R(s0 + x) }, { "label", lb }, { "point", O(p) }, { "azimuth_deg", R(az) } });
                }
                if (Has(a, "csv_path")) Csv(S(a, "csv_path"), res.Select(d => { var p = (double[])d["point"]; return new D { { "ly_trinh", d["label"] }, { "khoang_cach", d["station"] }, { "x_dong", p[0] }, { "y_bac", p[1] }, { "z", p[2] }, { "phuong_vi", d["azimuth_deg"] } }; }).ToList()); return new D { { "length", R(L) }, { "count", res.Count }, { "stations", res.Take(300).ToArray() }, { "csv", S(a, "csv_path") } };
            }, Cat("id:str!:ID tim tuyến", "interval:num:Khoảng cách cọc", "stations:nums:Lý trình thêm (m)", "start_station:num:Lý trình đầu tuyến (m)", "text_height:num", "tick:num:Chiều dài vạch cọc", "decimals:int", "draw:bool:false = chỉ tính", "csv_path:str", "font:str", SYM));
            T("cross_lines", Mode.Write, "Vẽ đường cắt ngang vuông góc với tim tuyến.", a =>
            {
                Element e = ById(a["id"]); ChainableElement c = e.AsChainableElement(); double L = c.Length, l = N(a, "left"), r = N(a, "right"), s0 = N(a, "start_station"), iv = N(a, "interval"); var st = Arr(a, "stations").Select(x => ToD(x) - s0).ToList(); if (iv > 0) { if (L / iv > 5000) throw new ToolError("Quá nhiều mặt cắt."); for (double x = 0; x <= L + 1e-6; x += iv) st.Add(Math.Min(x, L)); } return st.Where(x => x >= -1e-6 && x <= L + 1e-6).Distinct().OrderBy(x => x).Select(x => { Point3d p = c.PointAtDistance(x), q0 = c.PointAtDistance(Math.Max(0, x - L * 1e-5)), q1 = c.PointAtDistance(Math.Min(L, x + L * 1e-5)); double t = Math.Atan2(q1.Y - q0.Y, q1.X - q0.X), nx = -Math.Sin(t), ny = Math.Cos(t); D d = Add(Line(new[] { Pt(p.X + nx * l, p.Y + ny * l, p.Z), Pt(p.X - nx * r, p.Y - ny * r, p.Z) }), a); d["station"] = Km(s0 + x, 2); return d; }).ToArray();
            }, Cat("id:str!", "left:num!", "right:num!", "interval:num", "stations:nums", "start_station:num", SYM));
            T("draw_grid_axes", Mode.Write, "Vẽ lưới trục công trình với vòng tròn tên trục.", a =>
            {
                Point3d o = P(a, "origin", Pt(0, 0)); double[] sx = Arr(a, "x_spacings").Select(ToD).ToArray(), sy = Arr(a, "y_spacings").Select(ToD).ToArray(); double W = sx.Sum(), H = sy.Sum(), r = N(a, "bubble_radius", Math.Max(W, H) * .02), ex = N(a, "extension", r * 3); if (r <= 0) throw new ToolError("Thiếu khoảng cách trục."); string[] nx = Has(a, "x_names") ? Strs(a, "x_names") : Enumerable.Range(1, sx.Length + 1).Select(i => i.ToString()).ToArray(), ny = Has(a, "y_names") ? Strs(a, "y_names") : Enumerable.Range(0, sy.Length + 1).Select(i => ((char)('A' + i % 26)).ToString()).ToArray(); if (nx.Length < sx.Length + 1 || ny.Length < sy.Length + 1) throw new ToolError("Số tên trục phải bằng số khoảng cách + 1."); int n = 0;
                Action<Point3d, string> bub = (p, s) => { Matrix3d m = RotZ(0); Add((Element)App.CreateEllipseElement2(null, ref p, r, r, ref m, MsdFillMode.NotFilled), Without(a, "line_style")); PutText(s, p, 0, TArg(r, "CenterCenter", a)); }; double x = o.X; for (int i = 0; i <= sx.Length; i++) { Add(Line(new[] { Pt(x, o.Y - ex, o.Z), Pt(x, o.Y + H + ex, o.Z) }), a); bub(Pt(x, o.Y - ex - r, o.Z), nx[i]); bub(Pt(x, o.Y + H + ex + r, o.Z), nx[i]); n++; if (i < sx.Length) x += sx[i]; }
                double y = o.Y; for (int i = 0; i <= sy.Length; i++) { Add(Line(new[] { Pt(o.X - ex, y, o.Z), Pt(o.X + W + ex, y, o.Z) }), a); bub(Pt(o.X - ex - r, y, o.Z), ny[i]); bub(Pt(o.X + W + ex + r, y, o.Z), ny[i]); n++; if (i < sy.Length) y += sy[i]; } return new D { { "axes", n }, { "width", W }, { "height", H } };
            }, Cat("origin:point", "x_spacings:nums!", "y_spacings:nums!", "x_names:strs", "y_names:strs", "bubble_radius:num", "extension:num", "font:str", SYM));
            T("draw_coordinate_grid", Mode.Write, "Vẽ lưới toạ độ (đường hoặc dấu chữ thập) kèm nhãn trong khung.", a =>
            {
                Point3d[] q = Pts(a, "range", 2); double x0 = Math.Min(q[0].X, q[1].X), x1 = Math.Max(q[0].X, q[1].X), y0 = Math.Min(q[0].Y, q[1].Y), y1 = Math.Max(q[0].Y, q[1].Y), s = N(a, "spacing"), h = N(a, "text_height", s * .03); if (s <= 0 || (x1 - x0) / s * ((y1 - y0) / s) > 40000) throw new ToolError("spacing không hợp lệ."); bool cr = B(a, "crosses", true); double k = N(a, "cross_size", s * .1) / 2; int n = 0; string f = "F0"; var ic = CultureInfo.InvariantCulture;
                for (double x = Math.Ceiling(x0 / s) * s; x <= x1 + 1e-9; x += s) { if (!cr) Add(Line(new[] { Pt(x, y0), Pt(x, y1) }), a); PutText(x.ToString(f, ic), Pt(x + h * .3, y0 + h * .3), 90, TArg(h, "LeftTop", a)); for (double y = Math.Ceiling(y0 / s) * s; cr && y <= y1 + 1e-9; y += s) { Add(Line(new[] { Pt(x - k, y), Pt(x + k, y) }), a); Add(Line(new[] { Pt(x, y - k), Pt(x, y + k) }), a); n++; } }
                for (double y = Math.Ceiling(y0 / s) * s; y <= y1 + 1e-9; y += s) { if (!cr) Add(Line(new[] { Pt(x0, y), Pt(x1, y) }), a); PutText(y.ToString(f, ic), Pt(x0 + h * .3, y + h * .3), 0, TArg(h, "LeftBottom", a)); } return new D { { "crosses", n } };
            }, Cat("range:points!", "spacing:num!", "crosses:bool:Dấu + thay cho đường kẻ (mặc định true)", "cross_size:num", "text_height:num", "font:str", SYM));
            T("circular_curve", Mode.Write, "Tính và vẽ đường cong tròn tại đỉnh: cho đỉnh, 2 hướng tuyến và bán kính. Trả về T, P, K, góc chuyển hướng.", a =>
            {
                Point3d p = P(a, "before"), i = P(a, "vertex"), q = P(a, "after"); double r = N(a, "radius"); Point3d[] f = FilletCalc(p, i, i, q, r); double T0 = Dist(f[1], i), d = Math.PI - 2 * Math.Atan(r / T0); Point3d t1 = f[1], t2 = f[2], c = f[0]; double k = Dist(c, i); Point3d m = Pt(c.X + (i.X - c.X) / k * r, c.Y + (i.Y - c.Y) / k * r, c.Z); D res = B(a, "draw", true) ? Add((Element)App.CreateArcElement3(null, ref t1, ref m, ref t2), a) : new D(); res["deflection_deg"] = R(Deg(d)); res["T"] = R(T0); res["P"] = R(k - r); res["K"] = R(r * d); res["TD"] = O(t1); res["TC"] = O(t2); res["P_point"] = O(m); res["center"] = O(c); return res;
            }, Cat("before:point!:Điểm trên cánh tuyến trước", "vertex:point!", "after:point!", "radius:num!", "draw:bool", SYM));
            T("get_coordinate_system", Mode.Read, "Đọc hệ toạ độ địa lý của model.", a => { GeographicCoordinateSystem g = null; try { g = Model.GetGCS(true); } catch (COMException) { } if (g == null) return "Model chưa gắn hệ toạ độ địa lý."; return new D { { "name", g.Name }, { "description", g.Description }, { "projection", g.ProjectionName }, { "datum", g.DatumName }, { "ellipsoid", g.EllipsoidName }, { "units", g.Units }, { "false_easting", g.FalseEasting }, { "scale", g.ScaleReduction } }; });
            T("set_coordinate_system", Mode.Write, "Gắn hệ toạ độ địa lý theo tên khoá trong thư viện Bentley (không dịch chuyển hình vẽ).", a => { GeographicCoordinateSystem g = App.CreateGCSFromKeyName(S(a, "key_name")); if (g == null) throw new ToolError("Không có hệ toạ độ này."); Model.WriteGCS(g, true, false); return new D { { "name", g.Name }, { "description", g.Description } }; }, "key_name:str!:Ví dụ LL84, UTM84-48N");
            T("convert_coordinates", Mode.Read, "Đổi giữa toạ độ bản vẽ và kinh vĩ độ theo hệ toạ độ của model.", a => { GeographicCoordinateSystem g = Model.GetGCS(true); if (g == null) throw new ToolError("Model chưa gắn hệ toạ độ."); return Pts(a, "points").Select(q => { if (B(a, "from_lat_long")) { var l = new GeoPoint3D { Latitude = q.X, Longitude = q.Y, Elevation = q.Z }; return O(g.MasterUnitsFromLatLong(ref l)); } Point3d p = q; GeoPoint3D r = g.LatLongFromMasterUnits(ref p); return new[] { Math.Round(r.Latitude, 9), Math.Round(r.Longitude, 9), R(r.Elevation) }; }).ToArray(); }, "points:points!:[x,y,z] bản vẽ, hoặc [vĩ độ, kinh độ, cao]", "from_lat_long:bool");
        }
        static D Merge(D a, string k, object v) { var d = new D(a); d[k] = v; return d; }
        static D Without(D a, string k) { var d = new D(a); d.Remove(k); return d; }
        static Point3d[] PtsOf(Element e)
        {
            Point3d[] v = Verts(e); if (v != null) return v; if (e.IsTextElement()) return new[] { e.AsTextElement().get_Origin() }; if (e.IsTextNodeElement()) return new[] { e.AsTextNodeElement().Origin }; if (e.IsCellElement()) return new[] { e.AsCellElement().Origin }; if (e.IsSharedCellElement()) return new[] { e.AsSharedCellElement().Origin }; if (e.IsEllipseElement()) return new[] { e.AsEllipseElement().CenterPoint }; if (e.IsArcElement()) return new[] { e.AsArcElement().StartPoint, e.AsArcElement().EndPoint };
            if (e.IsComplexElement()) { var l = new List<Point3d>(); foreach (Element s in List(e.AsComplexElement().GetSubElements())) foreach (Point3d p in PtsOf(s)) if (l.Count == 0 || Dist(l[l.Count - 1], p) > 1e-9) l.Add(p); return l.ToArray(); } throw new ToolError("Loại " + e.Type + " không có toạ độ đỉnh.");
        }

        // ================= KHOI 3D =================
        static void Need3D() { if (!Model.Is3D) throw new ToolError("Model hiện hành là 2D. Hãy tạo model 3D bằng create_model (is_3d=true)."); }
        static D Solid(SmartSolidElement s, D a) { if (s == null) throw new ToolError("MicroStation không tạo được khối."); Element e = (Element)s; if (Has(a, "rotate")) { Point3d r = P(a, "rotate"), z = Pt(0, 0, 0); e.Rotate(ref z, Rad(r.X), Rad(r.Y), Rad(r.Z)); } if (Has(a, "origin")) { Point3d o = P(a, "origin"); e.Move(ref o); } return Done(e, a); }
        static D Done(Element e, D a) { D d = Add(e, a); if (e.IsSmartSolidElement) d["volume"] = Try(() => R(e.AsSmartSolidElement.ComputeVolume())); d["range"] = Try(() => new[] { O(e.Range.Low), O(e.Range.High) }); return d; }
        static SmartSolidElement AsSolid(Element e) { if (e.IsSmartSolidElement) return e.AsSmartSolidElement; Element c = List(App.SmartSolid.ConvertToSmartSolidElement(e)).FirstOrDefault(); if (c == null || !c.IsSmartSolidElement) throw new ToolError("Phần tử " + e.ID64 + " không phải khối."); return c.AsSmartSolidElement; }
        static void Solids()
        {
            T("create_solid", Mode.Write, "Tạo khối 3D: box, cylinder, cone, sphere, torus, wedge. Khối dựng tại gốc, xoay rồi dời tới origin; kết quả trả về range thật để kiểm tra vị trí.", a =>
            {
                Need3D(); SmartSolid s = App.SmartSolid; switch (S(a, "shape").ToLowerInvariant())
                {
                    case "box": return Solid(s.CreateSlab(null, N(a, "width"), N(a, "length"), N(a, "height")), a);
                    case "cylinder": return Solid(s.CreateCylinder(null, N(a, "radius"), N(a, "height")), a);
                    case "cone": return Solid(s.CreateCone(null, N(a, "top_radius"), N(a, "radius"), N(a, "height")), a);
                    case "sphere": return Solid(s.CreateSphere(null, N(a, "radius")), a);
                    case "torus": return Solid(s.CreateTorus(null, N(a, "radius"), N(a, "profile_radius"), N(a, "angle", 360)), a);
                    case "wedge": return Solid(s.CreateWedge(null, N(a, "radius"), N(a, "height"), N(a, "angle", 90)), a);
                }
                throw new ToolError("shape: box, cylinder, cone, sphere, torus, wedge");
            }, Cat("shape:str!", "origin:point", "rotate:point:Góc xoay quanh X, Y, Z (độ)", "width:num", "length:num", "height:num", "radius:num", "top_radius:num", "profile_radius:num", "angle:num", SYM));
            T("extrude", Mode.Write, "Đùn hình khép kín thành khối theo phương pháp tuyến.", a => { Need3D(); Element e = ById(a["id"]); SmartSolidElement s = App.SmartSolid.ExtrudeClosedPlanarCurve(e, N(a, "height"), N(a, "backward"), true); D r = Done((Element)s, a); if (B(a, "delete_source")) Model.RemoveElement(e); return r; }, Cat("id:str!", "height:num!", "backward:num:Đùn thêm về phía ngược lại", "delete_source:bool", SYM));
            T("revolve", Mode.Write, "Xoay biên dạng quanh trục.", a => { Need3D(); Point3d p = P(a, "axis_point"), v = P(a, "axis"); var x = new Vector3d { X = v.X, Y = v.Y, Z = v.Z }; return Done((Element)App.SmartSolid.RevolveProfile(ById(a["id"]), ref p, ref x, Rad(N(a, "angle", 360)), N(a, "thickness")), a); }, Cat("id:str!", "axis_point:point!", "axis:point!:Vectơ phương trục", "angle:num", "thickness:num", SYM));
            T("sweep", Mode.Write, "Quét biên dạng dọc theo đường dẫn.", a => { Need3D(); return Done((Element)App.SmartSolid.SweepProfileAlongPath(ById(a["profile_id"]), ById(a["path_id"])), a); }, Cat("profile_id:str!", "path_id:str!", SYM));
            T("solid_boolean", Mode.Write, "Hợp, giao, trừ khối 3D. Phép trừ: khối đầu trừ các khối sau.", a =>
            {
                Need3D(); var l = Pick(a, 2); SmartSolid s = App.SmartSolid; SmartSolidElement r = AsSolid(l[0]); string op = S(a, "operation").ToLowerInvariant(); foreach (Element e in l.Skip(1)) { SmartSolidElement t = AsSolid(e); if (op == "union") r = s.SolidUnion(r, t); else if (op == "subtract") r = s.SolidSubtract(r, t); else if (op == "intersect") r = s.SolidIntersect(r, t); else throw new ToolError("operation: union, subtract, intersect"); if (r == null) throw new ToolError("Phép toán khối thất bại."); }
                D d = Done((Element)r, a); if (B(a, "delete_source", true)) foreach (Element e in l) Model.RemoveElement(e); return d;
            }, Cat("operation:str!:union, subtract, intersect", SEL, "delete_source:bool", SYM));
            T("solid_edge", Mode.Write, "Bo tròn hoặc vát cạnh khối gần điểm chỉ định; hoặc làm rỗng (shell).", a =>
            {
                Need3D(); Element e = ById(a["id"]); SmartSolidElement s = AsSolid(e), r; SmartSolid k = App.SmartSolid; string op = S(a, "operation").ToLowerInvariant(); if (op == "fillet") { Point3d[] p = Pts(a, "points"); r = k.BlendEdges(s, ref p, N(a, "size"), false); } else if (op == "chamfer") { Point3d p = Pts(a, "points")[0]; r = k.ChamferEdge(s, ref p, N(a, "size"), N(a, "size2", N(a, "size")), false); } else if (op == "shell") r = k.ThinShell(s, N(a, "size")); else throw new ToolError("operation: fillet, chamfer, shell");
                D d = Done((Element)r, a); Model.RemoveElement(e); return d;
            }, Cat("id:str!", "operation:str!:fillet, chamfer, shell", "points:points:Điểm gần cạnh", "size:num!", "size2:num", SYM));
        }

        // ================= NANG CAO =================
        // Cac key-in co the chay ma ngoai: chi cho phep khi bat 'chay ma'
        public static bool CodeKeyin(string k)
        {
            foreach (string part in k.Split(';')) { string s = part.Trim().ToLowerInvariant(); if (s.Length == 0) continue; if ("!%@$".IndexOf(s[0]) >= 0) return true; if (Regex.IsMatch(s, @"^(vba?|py[a-z]*|mac[a-z]*|mdl|dos|csha[a-z]*|scri[a-z]*)(\s|$)")) return true; }
            return false;
        }
        static void Advanced()
        {
            T("send_keyin", Mode.Delete, "Gửi key-in bất kỳ của MicroStation, có thể kèm các điểm data và reset. Dùng khi chưa có công cụ riêng.", a =>
            {
                string k = S(a, "keyin"); if (!Program.AllowCode && CodeKeyin(k)) throw new ToolError("Key-in này chạy mã ngoài (VBA/Python/MDL/lệnh hệ thống), đang tắt trong cài đặt tiện ích.");
                D r = Key(k); foreach (object o in Arr(a, "points")) { Point3d p = ToPt(o); App.CadInputQueue.SendDataPoint(ref p, I(a, "view", 1)); } if (B(a, "reset")) App.CadInputQueue.SendReset(); if (B(a, "default_command")) App.CommandState.StartDefaultCommand(); r["prompt"] = Try(() => App.MessageCenter.StatusPrompt); r["message"] = Try(() => App.MessageCenter.StatusMessage); return r;
            }, "keyin:str!:Ví dụ 'place smartline'", "points:points:Điểm bấm trái sau key-in", "view:int", "reset:bool:Bấm phải sau cùng", "default_command:bool:Về lệnh chọn sau khi xong");
            T("batch", Mode.Delete, "Chạy tuần tự nhiều công cụ trong một lần gọi, nhanh hơn nhiều. Tham chiếu ID kết quả trước bằng '$n.id' (n là số thứ tự từ 1).", a =>
            {
                var res = new List<object>(); int ok = 0; bool stop = B(a, "stop_on_error", true); int i = 0; if (B(a, "undo_mark", true)) Key("mark");
                foreach (object o in Arr(a, "calls"))
                {
                    i++; var c = o as D; if (c == null || !Has(c, "tool")) throw new ToolError("Mỗi mục phải là {tool, args}."); string n = S(c, "tool"); if (n == "batch") throw new ToolError("Không lồng batch."); try { object r = Program.RunTool(n, (D)Subst(Get(c, "args") ?? new D(), res)); var img = r as ImageResult; res.Add(img != null ? img.Info : r); ok++; } catch (Exception ex) { res.Add(new D { { "error", Program.Explain(ex) }, { "call", i }, { "tool", n } }); if (stop) break; }
                }
                return new D { { "succeeded", ok }, { "total", Arr(a, "calls").Length }, { "results", B(a, "brief") ? res.Where(x => x is D && ((D)x).ContainsKey("error")).ToList() : res } };
            }, "calls:objs!:[{tool:'draw_line', args:{...}}, ...]", "stop_on_error:bool:Mặc định true", "undo_mark:bool:Đặt mốc hoàn tác trước khi chạy (mặc định true)", "brief:bool:Chỉ trả về lỗi");
            T("print_pdf", Mode.Write, "In model hoặc sheet hiện hành ra PDF.", a =>
            {
                string p = S(a, "path"); if (p.IndexOf('"') >= 0) throw new ToolError("Đường dẫn không hợp lệ."); if (File.Exists(p) && !B(a, "overwrite")) throw new ToolError("File đã tồn tại."); foreach (string k in new[] { "paper", "driver", "pen_table" }) if (S(a, k, "").IndexOfAny(new[] { ';', '\n', '"' }) >= 0) throw new ToolError(k + " chứa ký tự không hợp lệ."); DateTime t0 = DateTime.Now.AddSeconds(-2); string ar = S(a, "area", Model.Type == MsdModelType.Sheet ? "sheet" : "fit").ToLowerInvariant(); string bk = ar == "fit" ? "print boundary fit all" : ar == "sheet" ? "print boundary sheet" : ar == "fence" ? "print boundary fence" : ar == "view" ? "print boundary view" : null; if (bk == null) throw new ToolError("area: fit, sheet, fence, view");
                var log = new List<D>(); foreach (string k in new[] { "print driver " + S(a, "driver", "pdf.pltcfg"), Has(a, "paper") ? "print papername " + S(a, "paper") : null, Has(a, "landscape") ? "print orientation " + (B(a, "landscape") ? "landscape" : "portrait") : null, bk, Has(a, "scale") ? "print scale " + N(a, "scale").ToString(CultureInfo.InvariantCulture) : "print maximize", Has(a, "color_mode") ? "print colormode " + En(S(a, "color_mode"), ColorMode.color) : null, Has(a, "pen_table") ? "print pentable attach " + S(a, "pen_table") : null, "print execute " + p }) if (k != null) log.Add(Key(k));
                for (int i = 0; i < 40 && !(File.Exists(p) && File.GetLastWriteTime(p) >= t0); i++) System.Threading.Thread.Sleep(250); if (!File.Exists(p) || File.GetLastWriteTime(p) < t0) throw new ToolError("MicroStation chưa tạo được PDF. Thông báo: " + string.Join(" | ", log.Select(l => l["keyin"] + " -> " + l["message"]))); return new D { { "path", p }, { "bytes", new FileInfo(p).Length } };
            }, "path:str!", "area:str:fit, sheet, fence, view", "paper:str:Tên khổ giấy trong pltcfg, ví dụ 'ISO A3'", "landscape:bool", "scale:num", "color_mode:str:color, monochrome, grayscale", "pen_table:str", "driver:str:Mặc định pdf.pltcfg", "overwrite:bool");
            T("get_config_variable", Mode.Read, "Đọc biến cấu hình workspace.", a => Strs(a, "names").ToDictionary(n => n, n => App.ActiveWorkspace.IsConfigurationVariableDefined(n) ? (object)App.ActiveWorkspace.ConfigurationVariableValue(n, B(a, "expand", true)) : null), "names:strs!", "expand:bool");
            T("get_api_value", Mode.Read, "Đọc giá trị bất kỳ trong mô hình đối tượng MicroStation, ví dụ 'ActiveDesignFile.Models.Count' hoặc 'ActiveModelReference.Attachments[1].LogicalName'.", a => { object o = App; foreach (Match m in Regex.Matches(S(a, "path"), @"([A-Za-z_]\w*)(?:\[([^\]]+)\])?")) { try { o = Prop(o, m.Groups[1].Value); if (m.Groups[2].Success) { string s = m.Groups[2].Value.Trim('"', '\''); int i; o = Prop(o, "Item", int.TryParse(s, out i) ? (object)i : s); } } catch (Exception ex) { throw new ToolError("Không đọc được '" + m.Value + "': " + Program.Explain(ex)); } if (o == null) return null; } if (o is Point3d) return O((Point3d)o); if (o is DateTime) return ((DateTime)o).ToString("s"); if (o.GetType().IsPrimitive || o is string || o is Enum) return Convert.ToString(o, CultureInfo.InvariantCulture); return "(đối tượng " + (Marshal.IsComObject(o) ? "COM" : o.GetType().Name) + ")"; }, "path:str!");
            T("search_api", Mode.Read, "Tra cứu API MicroStation: tìm kiểu, hàm, thuộc tính, enum theo tên. Dùng trước khi viết run_csharp.", a => { string q = S(a, "query"); var l = new List<string>(); foreach (Type t in AllTypes().Where(x => !x.Name.EndsWith("Class")).OrderBy(x => x.Name)) { bool tm = ContainsCI(t.Name, q); if (t.IsEnum) { if (tm) l.Add("enum " + t.Name + ": " + string.Join(", ", Enum.GetNames(t))); continue; } if (Has(a, "type") && !t.Name.Equals(S(a, "type"), StringComparison.OrdinalIgnoreCase)) continue; foreach (MemberInfo m in t.GetMembers()) if ((ContainsCI(m.Name, q) || (tm && Has(a, "type"))) && !m.Name.StartsWith("get_") && !m.Name.StartsWith("set_") && !m.Name.StartsWith("zz")) l.Add(t.Name + "." + m); if (l.Count > 400) break; } return l.Distinct().Take(I(a, "limit", 60)).ToArray(); }, "query:str!", "type:str:Chỉ trong kiểu này", "limit:int");
            T("run_csharp", Mode.Code, "Biên dịch và chạy mã C# 5 trực tiếp trên API MicroStation. Biến có sẵn: app, file, model; dùng 'return' để trả kết quả.", a => RunCs(S(a, "code")), "code:str!");
            T("run_vba_macro", Mode.Code, "Nạp project VBA (.mvba) và chạy macro.", a => { if (Has(a, "project_path")) Key("vba load \"" + S(a, "project_path") + "\""); return Key("vba run " + S(a, "macro")); }, "macro:str!:Ví dụ [Project]Module1.Main", "project_path:str");
            T("run_python", Mode.Code, "Chạy script Python bằng Python tích hợp của MicroStation 2025.", a => { string p = S(a, "path"); if (p == null) { if (!Has(a, "code")) throw new ToolError("Cần code hoặc path."); p = Path.Combine(Path.GetTempPath(), "mstn_mcp_" + DateTime.Now.ToString("HHmmssfff") + ".py"); File.WriteAllText(p, S(a, "code"), new UTF8Encoding(false)); } D r = Key("python load " + p); r["script"] = p; return r; }, "code:str", "path:str");
        }
        static Type[] AllTypes() { try { return typeof(Element).Assembly.GetTypes(); } catch (ReflectionTypeLoadException ex) { return ex.Types.Where(t => t != null).ToArray(); } }
        enum ColorMode { color, monochrome, grayscale }
        static object Prop(object o, string n, params object[] idx) { return o.GetType().InvokeMember(n, BindingFlags.GetProperty | BindingFlags.GetField | BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase, null, o, idx, CultureInfo.InvariantCulture); }
        public static object Subst(object v, List<object> res)
        {
            var d = v as D; if (d != null) return d.ToDictionary(k => k.Key, k => Subst(k.Value, res)); var l = v as object[]; if (l != null) return l.Select(x => Subst(x, res)).ToArray(); var s = v as string;
            if (s != null) { Match m = Regex.Match(s, @"^\$(\d+)\.(\w+)$"); if (m.Success) { int i = int.Parse(m.Groups[1].Value) - 1; if (i < 0 || i >= res.Count) throw new ToolError("Tham chiếu " + s + " không hợp lệ."); var r = res[i] as D; object x; if (r == null || !r.TryGetValue(m.Groups[2].Value, out x)) throw new ToolError("Kết quả " + (i + 1) + " không có " + m.Groups[2].Value); return x; } } return v;
        }
        static object RunCs(string code)
        {
            string src = "using System;using System.Linq;using System.IO;using System.Text;using System.Collections.Generic;using Bentley.Interop.MicroStationDGN;\npublic static class Script{public static object Run(Bentley.Interop.MicroStationDGN.Application app,DesignFile file,ModelReference model){\n#line 1\n" + code + "\n#pragma warning disable 0162\nreturn null;}}";
            var ps = new System.CodeDom.Compiler.CompilerParameters { GenerateInMemory = true }; ps.ReferencedAssemblies.AddRange(new[] { "System.dll", "System.Core.dll", Program.FindInterop() }); using (var cs = new Microsoft.CSharp.CSharpCodeProvider())
            {
                var r = cs.CompileAssemblyFromSource(ps, src); if (r.Errors.HasErrors) throw new ToolError("Lỗi biên dịch:\n" + string.Join("\n", r.Errors.Cast<System.CodeDom.Compiler.CompilerError>().Where(e => !e.IsWarning).Take(15).Select(e => "dòng " + e.Line + ": " + e.ErrorText)));
                object o = r.CompiledAssembly.GetType("Script").GetMethod("Run").Invoke(null, new object[] { App, File0, Model }); return o == null ? "Đã chạy xong." : Marshal.IsComObject(o) ? "(đối tượng COM)" : o;
            }
        }

        // --- chup cua so ---
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        static ImageResult Capture(int maxW)
        {
            SetProcessDPIAware(); IntPtr h = Process.GetProcessById(App.ProcessID).MainWindowHandle; if (h == IntPtr.Zero) throw new ToolError("Không tìm thấy cửa sổ MicroStation."); if (IsIconic(h)) throw new ToolError("Cửa sổ MicroStation đang thu nhỏ, hãy mở lên."); RECT r; GetWindowRect(h, out r); int w = r.R - r.L, ht = r.B - r.T; if (w < 10 || ht < 10) throw new ToolError("Cửa sổ quá nhỏ.");
            using (var bmp = new Bitmap(w, ht, PixelFormat.Format24bppRgb))
            {
                using (Graphics g = Graphics.FromImage(bmp)) { IntPtr dc = g.GetHdc(); bool ok; try { ok = PrintWindow(h, dc, 2); } finally { g.ReleaseHdc(dc); } if (!ok) throw new ToolError("Không chụp được cửa sổ."); }
                double k = Math.Min(1.0, Math.Max(300, Math.Min(maxW, 2400)) / (double)w); using (var o = new Bitmap(Math.Max(1, (int)(w * k)), Math.Max(1, (int)(ht * k)), PixelFormat.Format24bppRgb)) { using (Graphics g = Graphics.FromImage(o)) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(bmp, 0, 0, o.Width, o.Height); } using (var ms = new MemoryStream()) { o.Save(ms, ImageFormat.Png); return new ImageResult { Data = ms.ToArray(), Mime = "image/png", Info = new D { { "width", o.Width }, { "height", o.Height } } }; } }
            }
        }
    }
}
