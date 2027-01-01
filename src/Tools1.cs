// Cong cu: phien lam viec, file, model, level, style, ve hinh, sua hinh
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Bentley.Interop.MicroStationDGN;
using D = System.Collections.Generic.Dictionary<string, object>;

namespace MstnMcp
{
    static partial class Api
    {
        public const string Instructions = "Điều khiển MicroStation đang mở trên máy. Bắt đầu bằng get_session_info để biết file, model, đơn vị. Toạ độ và chiều dài tính theo đơn vị chính (master unit) của model; góc tính bằng độ. Nhiều đối tượng thì dùng batch. Trước khi xoá hoặc sửa hàng loạt theo filter, xem trước bằng find_elements và đặt undo_mark. Dùng capture_view để nhìn kết quả. Khi chưa có công cụ riêng, dùng send_keyin.";

        public static void RegisterAll() { Session(); Levels(); Draw(); Modify(); Annotate(); CellsRefs(); Data(); Civil(); Solids(); ParcelTools(); Advanced(); }

        static D ModelInfo(ModelReference m)
        {
            return new D { { "name", m.Name }, { "description", m.Description }, { "type", m.Type.ToString() }, { "is_3d", m.Is3D }, { "active", m.IsActive }, { "read_only", m.IsReadOnly } };
        }
        static MeasurementUnit Unit(string u)
        {
            double n, d = 1; var sys = MsdMeasurementSystem.Metric; string lab = u;
            switch (u.ToLowerInvariant())
            {
                case "m": n = 1; break; case "mm": n = 1000; break; case "cm": n = 100; break; case "dm": n = 10; break; case "km": n = 1; d = 1000; break;
                case "ft": n = 10000; d = 3048; sys = MsdMeasurementSystem.English; break; case "in": n = 10000; d = 254; sys = MsdMeasurementSystem.English; break;
                default: throw new ToolError("Đơn vị hỗ trợ: mm, cm, dm, m, km, ft, in.");
            }
            return new MeasurementUnit { System = sys, Base = MsdMeasurementBase.Meter, UnitsPerBaseNumerator = n, UnitsPerBaseDenominator = d, Label = lab };
        }

        static void Session()
        {
            T("get_session_info", Mode.Read, "Thông tin phiên MicroStation: phiên bản, file, model, đơn vị, level hiện hành, số phần tử đang chọn.", a =>
            {
                var d = new D { { "version", App.Version }, { "server_version", Program.Version }, { "has_file", App.HasActiveDesignFile } };
                if (!App.HasActiveDesignFile) return d;
                ModelReference m = Model;
                d["file"] = File0.FullName; d["format"] = File0.Format.ToString(); d["model"] = ModelInfo(m);
                d["master_unit"] = Try(() => m.get_MasterUnit().Label); d["sub_unit"] = Try(() => m.get_SubUnit().Label); d["sub_per_master"] = Try(() => m.SubUnitsPerMasterUnit);
                d["model_count"] = File0.Models.Count; d["reference_count"] = Try(() => m.Attachments.Count);
                d["active_level"] = Try(() => App.ActiveSettings.Level.Name); d["selected"] = Try(() => List(m.GetSelectedElements()).Count);
                d["extents"] = Try(() => { Range3d r = m.Range(false); return new[] { O(r.Low), O(r.High) }; });
                d["annotation_scale"] = Try(() => m.GetSheetDefinition().AnnotationScaleFactor);
                d["read_only_mode"] = Program.ReadOnly; d["code_enabled"] = Program.AllowCode;
                return d;
            });
            T("open_file", Mode.Write, "Mở file DGN/DWG/DXF trong MicroStation (thay file đang mở).", a => { App.OpenDesignFile(S(a, "path"), B(a, "read_only"), MsdV7Action.UpgradeToV8); return new D { { "file", File0.FullName } }; },
                "path:str!:Đường dẫn đầy đủ", "read_only:bool:Mở chỉ đọc");
            T("create_file", Mode.Write, "Tạo file DGN mới từ file seed. Không ghi đè file có sẵn.", a =>
            {
                string p = S(a, "path"); if (File.Exists(p)) throw new ToolError("File đã tồn tại: " + p);
                string seed = S(a, "seed") ?? App.ActiveWorkspace.ConfigurationVariableValue("MS_DESIGNSEED", true);
                App.CreateDesignFile(seed, p, B(a, "open", true)); return new D { { "file", p }, { "seed", seed } };
            }, "path:str!:Đường dẫn file mới", "seed:str:File seed (mặc định theo workspace)", "open:bool:Mở sau khi tạo (mặc định true)");
            T("save_file", Mode.Write, "Lưu file hiện hành.", a => { File0.Save(); return "Đã lưu " + File0.FullName; });
            T("save_as", Mode.Write, "Lưu thành file khác hoặc định dạng khác (DGN, DWG, DXF). Sau lệnh này MicroStation làm việc trên file mới.", a =>
            {
                string p = S(a, "path"); if (File.Exists(p) && !B(a, "overwrite")) throw new ToolError("File đã tồn tại. Đặt overwrite=true nếu muốn ghi đè.");
                string ext = Path.GetExtension(p).ToLowerInvariant();
                MsdDesignFileFormat f = ext == ".dwg" ? MsdDesignFileFormat.DWG : ext == ".dxf" ? MsdDesignFileFormat.DXF : MsdDesignFileFormat.V8;
                File0.SaveAs(p, B(a, "overwrite"), f); return new D { { "file", File0.FullName }, { "format", File0.Format.ToString() } };
            }, "path:str!:Đường dẫn, đuôi .dgn/.dwg/.dxf quyết định định dạng", "overwrite:bool:Cho phép ghi đè");
            T("backup_file", Mode.Write, "Lưu rồi sao chép file hiện hành thành bản dự phòng kèm ngày giờ, vẫn làm việc trên file gốc.", a =>
            {
                File0.Save(); string s = File0.FullName, dir = S(a, "folder") ?? Path.GetDirectoryName(s);
                string p = Path.Combine(dir, Path.GetFileNameWithoutExtension(s) + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + Path.GetExtension(s));
                using (var i = new FileStream(s, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var o = new FileStream(p, FileMode.CreateNew)) i.CopyTo(o);
                return new D { { "backup", p } };
            }, "folder:str:Thư mục lưu (mặc định cùng thư mục)");
            T("get_file_properties", Mode.Read, "Đọc thuộc tính file: tiêu đề, tác giả, công ty, ngày lưu.", a =>
            {
                DesignFile f = File0; return new D { { "title", Try(() => f.Title) }, { "subject", Try(() => f.Subject) }, { "author", Try(() => f.Author) }, { "company", Try(() => f.Company) }, { "client", Try(() => f.Client) }, { "manager", Try(() => f.Manager) }, { "keywords", Try(() => f.Keywords) }, { "comments", Try(() => f.Comments) },
                    { "last_saved_by", Try(() => f.LastSavedBy) }, { "last_saved", Try(() => f.DateLastSaved.ToString("s")) }, { "created", Try(() => f.DateCreated.ToString("s")) }, { "editing_minutes", Try(() => f.TotalEditingTime) } };
            });
            T("set_file_properties", Mode.Write, "Ghi thuộc tính file.", a =>
            {
                DesignFile f = File0; if (Has(a, "title")) f.Title = S(a, "title"); if (Has(a, "subject")) f.Subject = S(a, "subject"); if (Has(a, "author")) f.Author = S(a, "author"); if (Has(a, "company")) f.Company = S(a, "company");
                if (Has(a, "client")) f.Client = S(a, "client"); if (Has(a, "manager")) f.Manager = S(a, "manager"); if (Has(a, "keywords")) f.Keywords = S(a, "keywords"); if (Has(a, "comments")) f.Comments = S(a, "comments"); return "Đã cập nhật thuộc tính file.";
            }, "title:str", "subject:str", "author:str", "company:str", "client:str", "manager:str", "keywords:str", "comments:str");
            // --- model ---
            T("list_models", Mode.Read, "Liệt kê các model trong file.", a => File0.Models.Cast<ModelReference>().Select(ModelInfo).ToArray());
            T("create_model", Mode.Write, "Tạo model mới (Normal, Sheet hoặc Drawing), lấy thiết lập từ model hiện hành.", a =>
            {
                ModelReference m = File0.Models.Add(Model, S(a, "name"), S(a, "description", ""), En(S(a, "type"), MsdModelType.Normal), B(a, "is_3d")); if (B(a, "activate", true)) m.Activate(); return ModelInfo(m);
            }, "name:str!", "description:str", "type:str:Normal, Sheet, Drawing", "is_3d:bool", "activate:bool:Chuyển sang model mới (mặc định true)");
            T("activate_model", Mode.Write, "Chuyển sang model khác.", a => { File0.Models[S(a, "name")].Activate(); return ModelInfo(Model); }, "name:str!");
            T("copy_model", Mode.Write, "Nhân bản một model.", a => ModelInfo(File0.Models.Copy(File0.Models[S(a, "source")], S(a, "name"), S(a, "description", ""))), "source:str!", "name:str!", "description:str");
            T("rename_model", Mode.Write, "Đổi tên hoặc mô tả model.", a => { ModelReference m = File0.Models[S(a, "name")]; if (Has(a, "new_name")) m.Name = S(a, "new_name"); if (Has(a, "description")) m.Description = S(a, "description"); return ModelInfo(m); }, "name:str!", "new_name:str", "description:str");
            T("delete_model", Mode.Delete, "Xoá một model (không được là model hiện hành hoặc model mặc định).", a => { File0.Models.Delete(File0.Models[S(a, "name")]); return "Đã xoá model " + S(a, "name"); }, "name:str!");
            T("set_working_units", Mode.Write, "Đặt đơn vị làm việc của model hiện hành (chỉ đổi cách hiển thị, kích thước thật giữ nguyên).", a =>
            {
                ModelReference m = Model; if (Has(a, "master")) { MeasurementUnit mu = Unit(S(a, "master")); m.set_MasterUnit(ref mu); } if (Has(a, "sub")) { MeasurementUnit su = Unit(S(a, "sub")); m.set_SubUnit(ref su); } App.SaveSettings(); return new D { { "master", m.get_MasterUnit().Label }, { "sub", m.get_SubUnit().Label } };
            }, "master:str:mm, cm, dm, m, km, ft, in", "sub:str");
            T("set_annotation_scale", Mode.Write, "Đặt tỷ lệ chú thích của model, ví dụ 500 cho 1:500, có thể áp lại cho chú thích đã có.", a =>
            {
                ModelReference m = Model; if (m.Type != MsdModelType.Sheet) throw new ToolError("API MicroStation chỉ cho đặt tỷ lệ chú thích trên model loại Sheet. Với model thường, hãy đặt trong hộp Model Properties."); SheetDefinition s = m.GetSheetDefinition(); s.AnnotationScaleFactor = N(a, "scale"); m.SetSheetDefinition(s); if (B(a, "propagate", true)) m.PropagateAnnotationScale(); return new D { { "scale", m.GetSheetDefinition().AnnotationScaleFactor } };
            }, "scale:num!:Mẫu số tỷ lệ", "propagate:bool");
            T("set_sheet", Mode.Write, "Thiết lập khổ giấy cho sheet model.", a =>
            {
                ModelReference m = Model; SheetDefinition s = m.GetSheetDefinition(); s.IsEnabled = B(a, "enabled", true); if (Has(a, "width")) s.Width = N(a, "width"); if (Has(a, "height")) s.Height = N(a, "height"); if (Has(a, "origin")) { Point3d p = P(a, "origin"); Point2d so = new Point2d { X = p.X, Y = p.Y }; s.set_Origin(ref so); }
                if (Has(a, "sheet_name")) s.SheetName = S(a, "sheet_name"); if (Has(a, "sheet_number")) s.SheetNumber = I(a, "sheet_number"); m.SetSheetDefinition(s); return new D { { "width", s.Width }, { "height", s.Height }, { "name", s.SheetName } };
            }, "width:num", "height:num", "origin:point", "sheet_name:str", "sheet_number:int", "enabled:bool");
            // --- view ---
            T("list_views", Mode.Read, "Trạng thái các cửa sổ view.", a => File0.Views.Cast<View>().Select(v => new D { { "view", v.Index }, { "open", v.IsOpen }, { "model", Try(() => v.Model.Name) }, { "origin", Try(() => O(v.get_Origin())) }, { "extents", Try(() => O(v.get_Extents())) }, { "render", Try(() => v.RenderMode.ToString()) } }).ToArray());
            T("fit_view", Mode.Read, "Phóng vừa toàn bộ bản vẽ.", a => { View v = Vw(a); v.Fit(B(a, "include_references", true)); v.Redraw(); return "Đã fit view " + v.Index; }, "view:int:1-8, mặc định 1", "include_references:bool");
            T("zoom_view", Mode.Read, "Phóng tới khung toạ độ, tới các phần tử, hoặc theo hệ số.", a =>
            {
                View v = Vw(a);
                if (Has(a, "factor")) { v.Zoom(N(a, "factor")); v.Redraw(); return "Đã zoom."; }
                Point3d lo, hi;
                if (Has(a, "range")) { Point3d[] p = Pts(a, "range", 2); lo = p[0]; hi = p[1]; } else { Range3d r = RangeOf(Pick(a)); lo = r.Low; hi = r.High; }
                double mx = Math.Max(Math.Max(Math.Abs(hi.X - lo.X), Math.Abs(hi.Y - lo.Y)) * 0.1, 0.001), w = Math.Abs(hi.X - lo.X) + 2 * mx, h = Math.Abs(hi.Y - lo.Y) + 2 * mx;
                Point3d ext = v.get_Extents(); double asp = ext.X / ext.Y; if (w / h < asp) w = h * asp; else h = w / asp;
                Point3d c = Mid(lo, hi); Matrix3d id = RotZ(0); double z = Model.Is3D ? Math.Max(ext.Z, Math.Abs(hi.Z - lo.Z) * 2) : 0;
                Point3d o = Pt(c.X - w / 2, c.Y - h / 2, c.Z - z / 2), ex = Pt(w, h, z); v.SetArea(ref o, ref ex, ref id, Model.Is3D ? c.Z : 0); v.Redraw(); return new D { { "origin", O(o) }, { "extents", O(ex) } };
            }, Cat("view:int:1-8", "range:points:[[x1,y1],[x2,y2]]", "factor:num:<1 phóng to, >1 thu nhỏ", SEL));
            T("set_view", Mode.Read, "Đặt hướng nhìn, kiểu hiển thị và bật/tắt thuộc tính view.", a =>
            {
                View v = Vw(a); if (Has(a, "open")) v.IsOpen = B(a, "open");
                switch (S(a, "orientation", "").ToLowerInvariant()) { case "": break; case "top": v.SetToTop(); break; case "bottom": v.SetToBottom(); break; case "front": v.SetToFront(); break; case "back": v.SetToBack(); break; case "left": v.SetToLeft(); break; case "right": v.SetToRight(); break; case "iso": v.SetToIsometric(); break; default: throw new ToolError("orientation: top, bottom, front, back, left, right, iso"); }
                if (Has(a, "render_mode")) v.RenderMode = En(S(a, "render_mode"), MsdRenderingMode.WireFrame);
                if (Has(a, "grid")) v.DisplaysGrid = B(a, "grid"); if (Has(a, "fill")) v.DisplaysFill = B(a, "fill"); if (Has(a, "line_weights")) v.DisplaysLineWeights = B(a, "line_weights"); if (Has(a, "line_styles")) v.DisplaysLineStyles = B(a, "line_styles");
                if (Has(a, "text")) v.DisplaysText = B(a, "text"); if (Has(a, "dimensions")) v.DisplaysDimensions = B(a, "dimensions"); if (Has(a, "patterns")) v.DisplaysPatterns = B(a, "patterns"); if (Has(a, "constructions")) v.DisplaysConstructions = B(a, "constructions"); if (Has(a, "tags")) v.DisplaysTags = B(a, "tags"); if (Has(a, "level_symbology")) v.DisplaysLevelSymbology = B(a, "level_symbology");
                if (Has(a, "model")) v.Model = File0.Models[S(a, "model")];
                v.Redraw(); return "Đã cập nhật view " + v.Index;
            }, "view:int:1-8", "open:bool", "orientation:str:top, bottom, front, back, left, right, iso", "render_mode:str:WireFrame, HiddenLine, SmoothShade...", "model:str:Model hiển thị trong view", "grid:bool", "fill:bool", "line_weights:bool", "line_styles:bool", "text:bool", "dimensions:bool", "patterns:bool", "constructions:bool", "tags:bool", "level_symbology:bool");
            T("list_saved_views", Mode.Read, "Liệt kê saved view.", a => SavedViews().Select(v => new D { { "name", v.Name }, { "description", Try(() => v.Description) } }).ToArray());
            T("apply_saved_view", Mode.Read, "Áp một saved view vào cửa sổ view.", a =>
            {
                string n = S(a, "name"); SavedViewElement s = SavedViews().FirstOrDefault(x => x.Name.Equals(n, StringComparison.OrdinalIgnoreCase)); if (s == null) throw new ToolError("Không có saved view " + n);
                View v = Vw(a); v.ApplySavedViewElement(s, MsdCopyViewPort.KeepCurrent, false, true, true, true, true); v.Redraw(); return "Đã áp " + n;
            }, "name:str!", "view:int");
            T("capture_view", Mode.Read, "Chụp cửa sổ MicroStation đang hiển thị và trả về ảnh, để kiểm tra kết quả bằng mắt.", a => Capture(I(a, "max_width", 1400)), "max_width:int:Bề rộng ảnh tối đa (mặc định 1400)");
            T("undo", Mode.Write, "Hoàn tác n thao tác gần nhất, hoặc về mốc đã đặt bằng undo_mark.", a => { if (B(a, "to_mark")) return Key("undo mark"); D r = null; for (int i = 0; i < Math.Max(1, Math.Min(I(a, "count", 1), 200)); i++) r = Key("undo"); return r; }, "count:int:Mặc định 1", "to_mark:bool:Hoàn tác về mốc");
            T("redo", Mode.Write, "Làm lại n thao tác.", a => { D r = null; for (int i = 0; i < Math.Max(1, Math.Min(I(a, "count", 1), 200)); i++) r = Key("redo"); return r; }, "count:int");
            T("undo_mark", Mode.Write, "Đặt mốc để sau này hoàn tác một lần về đây. Nên gọi trước khi sửa hàng loạt.", a => Key("mark"));
        }
        static List<SavedViewElement> SavedViews()
        {
            var l = new List<SavedViewElement>(); SavedViewElement v = null;
            while (l.Count < 500) { SavedViewElement p = v; try { v = p == null ? File0.FindSavedView("*") : File0.FindSavedView("*", p); } catch (COMException) { break; } if (v == null) break; l.Add(v); }
            return l;
        }
        static Range3d RangeOf(List<Element> els)
        {
            Range3d r = els[0].Range; foreach (Element e in els.Skip(1)) { Range3d q = e.Range; r.Low = Pt(Math.Min(r.Low.X, q.Low.X), Math.Min(r.Low.Y, q.Low.Y), Math.Min(r.Low.Z, q.Low.Z)); r.High = Pt(Math.Max(r.High.X, q.High.X), Math.Max(r.High.Y, q.High.Y), Math.Max(r.High.Z, q.High.Z)); }
            return r;
        }
        static D Key(string k)
        {
            App.CadInputQueue.SendKeyin(k);
            return new D { { "keyin", k }, { "command", Try(() => App.MessageCenter.StatusCommand) }, { "prompt", Try(() => App.MessageCenter.StatusPrompt) }, { "message", Try(() => App.MessageCenter.StatusMessage) }, { "warning", Try(() => App.MessageCenter.StatusWarning) } };
        }

        // ================= LEVEL + STYLE =================
        static D LevelInfo(Level l)
        {
            return new D { { "name", l.Name }, { "number", l.Number }, { "description", l.Description }, { "color", Try(() => l.ElementColor) }, { "weight", Try(() => l.ElementLineWeight) }, { "line_style", Try(() => l.ElementLineStyle.Name) }, { "displayed", l.IsDisplayed }, { "frozen", l.IsFrozen }, { "locked", l.IsLocked }, { "plot", l.Plot }, { "active", l.IsActive } };
        }
        static readonly string[] LVL = { "color:any:Màu ByLevel", "weight:int", "line_style:str", "description:str", "number:int", "plot:bool:Có in", "displayed:bool", "frozen:bool", "locked:bool" };
        static void LevelSet(Level l, D a)
        {
            if (Has(a, "color")) l.ElementColor = Color(a["color"]); if (Has(a, "weight")) l.ElementLineWeight = I(a, "weight"); if (Has(a, "line_style")) l.ElementLineStyle = Style(S(a, "line_style")); if (Has(a, "description")) l.Description = S(a, "description");
            if (Has(a, "number")) l.Number = I(a, "number"); if (Has(a, "plot")) l.Plot = B(a, "plot"); if (Has(a, "displayed")) l.IsDisplayed = B(a, "displayed"); if (Has(a, "frozen")) l.IsFrozen = B(a, "frozen"); if (Has(a, "locked")) l.IsLocked = B(a, "locked");
        }
        static void RedrawAll() { App.RedrawAllViews(MsdDrawingMode.Normal); }
        static void Levels()
        {
            T("list_levels", Mode.Read, "Liệt kê level và thuộc tính.", a => { string p = S(a, "pattern", "*"); bool used = B(a, "used_only"); return File0.Levels.Cast<Level>().Where(l => Wild(l.Name, p) && (!used || l.IsInUse)).Select(LevelInfo).ToArray(); }, "pattern:str:Lọc tên, dùng * và ?", "used_only:bool:Chỉ level đang có phần tử");
            T("create_level", Mode.Write, "Tạo level, hoặc cập nhật nếu đã có.", a => { Level l = FindLevel(S(a, "name"), true); LevelSet(l, a); File0.RewriteLevels(); if (B(a, "set_active")) { l = FindLevel(S(a, "name")); App.ActiveSettings.Level = l; } return LevelInfo(FindLevel(S(a, "name"))); }, Cat("name:str!", LVL, "set_active:bool:Đặt làm level hiện hành"));
            T("modify_levels", Mode.Write, "Sửa thuộc tính các level khớp mẫu tên: màu, nét, hiển thị, đóng băng, khoá, in.", a => { string p = S(a, "pattern"); int n = 0; foreach (Level l in File0.Levels) if (Wild(l.Name, p)) { LevelSet(l, a); n++; } if (n == 0) throw new ToolError("Không có level khớp " + p); File0.RewriteLevels(); RedrawAll(); return new D { { "changed", n } }; }, Cat("pattern:str!:Tên level hoặc mẫu, ví dụ 'TIM_*'", LVL));
            T("rename_level", Mode.Write, "Đổi tên level.", a => { FindLevel(S(a, "name")).Name = S(a, "new_name"); File0.RewriteLevels(); return "Đã đổi tên."; }, "name:str!", "new_name:str!");
            T("delete_level", Mode.Delete, "Xoá level (level phải trống và không phải level hiện hành).", a => { Level l = FindLevel(S(a, "name")); if (l.IsInUse) throw new ToolError("Level đang có phần tử, hãy chuyển hoặc xoá phần tử trước."); File0.DeleteLevel(l); File0.RewriteLevels(); return "Đã xoá level."; }, "name:str!");
            T("isolate_levels", Mode.Write, "Chỉ hiện các level khớp mẫu, tắt các level khác. Gọi show_all=true để bật lại tất cả.", a =>
            {
                string[] ps = Strs(a, "patterns"); bool all = B(a, "show_all"); if (!all && ps.Length == 0) throw new ToolError("Cần patterns hoặc show_all."); int on = 0;
                foreach (Level l in File0.Levels) { bool s = all || ps.Any(p => Wild(l.Name, p)); if (l.IsDisplayed != s) try { l.IsDisplayed = s; } catch (COMException) { } if (s) on++; }
                File0.RewriteLevels(); RedrawAll(); return new D { { "shown", on } };
            }, "patterns:strs", "show_all:bool");
            T("get_active_settings", Mode.Read, "Thiết lập hiện hành: level, màu, nét, chữ, góc, tỷ lệ, cell, các khoá.", a =>
            {
                Settings s = App.ActiveSettings; return new D { { "level", Try(() => s.Level.Name) }, { "color", Try(() => s.Color) }, { "weight", Try(() => s.LineWeight) }, { "line_style", Try(() => s.LineStyle.Name) }, { "text_style", Try(() => TsInfo(s.TextStyle)) }, { "dimension_style", Try(() => s.DimensionStyle.Name) }, { "angle_deg", Try(() => R(Deg(s.Angle))) }, { "scale", Try(() => O(s.get_Scale())) }, { "cell", Try(() => s.CellName) },
                    { "snap_lock", Try(() => s.SnapLockEnabled) }, { "grid_lock", Try(() => s.GridLockEnabled) }, { "graphic_group_lock", Try(() => s.GraphicGroupLockEnabled) }, { "annotation_scale_on", Try(() => s.AnnotationScaleEnabled) } };
            });
            T("set_active_settings", Mode.Write, "Đặt thiết lập hiện hành cho các đối tượng vẽ sau.", a =>
            {
                Settings s = App.ActiveSettings; if (Has(a, "level")) s.Level = FindLevel(S(a, "level"), true); if (Has(a, "color")) s.Color = Color(a["color"]); if (Has(a, "weight")) s.LineWeight = Weight(a["weight"]); if (Has(a, "line_style")) s.LineStyle = Style(S(a, "line_style"));
                if (Has(a, "text_style")) s.TextStyle = File0.TextStyles[S(a, "text_style")]; if (Has(a, "dimension_style")) s.DimensionStyle = File0.DimensionStyles[S(a, "dimension_style")]; if (Has(a, "text_height")) { TextStyle t = s.TextStyle; t.Height = N(a, "text_height"); t.Width = N(a, "text_width", N(a, "text_height")); }
                if (Has(a, "angle")) s.Angle = Rad(N(a, "angle")); if (Has(a, "scale")) { double k = N(a, "scale"); Point3d sc = Pt(k, k, k); s.set_Scale(ref sc); } if (Has(a, "cell")) s.CellName = S(a, "cell"); if (Has(a, "graphic_group_lock")) s.GraphicGroupLockEnabled = B(a, "graphic_group_lock"); if (Has(a, "snap_lock")) s.SnapLockEnabled = B(a, "snap_lock"); if (Has(a, "grid_lock")) s.GridLockEnabled = B(a, "grid_lock"); if (Has(a, "annotation_scale_on")) s.AnnotationScaleEnabled = B(a, "annotation_scale_on"); return "Đã đặt.";
            }, "level:str", "color:any", "weight:any", "line_style:str", "text_style:str", "text_height:num", "text_width:num", "dimension_style:str", "angle:num", "scale:num", "cell:str", "graphic_group_lock:bool", "snap_lock:bool", "grid_lock:bool", "annotation_scale_on:bool");
            T("list_line_styles", Mode.Read, "Liệt kê kiểu nét.", a => File0.LineStyles.Cast<LineStyle>().Select(l => l.Name).Where(n => Wild(n, S(a, "pattern", "*"))).ToArray(), "pattern:str");
            T("list_text_styles", Mode.Read, "Liệt kê kiểu chữ.", a => File0.TextStyles.Cast<TextStyle>().Select(TsInfo).ToArray());
            T("create_text_style", Mode.Write, "Tạo hoặc cập nhật kiểu chữ. Chữ tiếng Việt nên dùng font Unicode như Arial, Times New Roman.", a =>
            {
                TextStyle t = null; string n = S(a, "name"); foreach (TextStyle x in File0.TextStyles) if (x.Name.Equals(n, StringComparison.OrdinalIgnoreCase)) t = x; if (t == null) t = File0.TextStyles.Add(App.ActiveSettings.TextStyle, n);
                if (Has(a, "font")) t.Font = Fnt(S(a, "font")); if (Has(a, "height")) { t.Height = N(a, "height"); t.Width = N(a, "width", N(a, "height")); } if (Has(a, "bold")) t.IsBold = B(a, "bold"); if (Has(a, "italic")) t.IsItalic = B(a, "italic"); if (Has(a, "color")) { t.UsesColor = true; t.Color = Color(a["color"]); } return TsInfo(t);
            }, "name:str!", "font:str", "height:num", "width:num", "bold:bool", "italic:bool", "color:any");
            T("list_fonts", Mode.Read, "Tìm font có trong file.", a => File0.Fonts.Cast<Font>().Where(f => Wild(f.Name, S(a, "pattern", "*"))).Take(I(a, "limit", 200)).Select(f => new D { { "name", f.Name }, { "type", f.Type.ToString() } }).ToArray(), "pattern:str", "limit:int");
            T("list_dimension_styles", Mode.Read, "Liệt kê kiểu kích thước.", a => File0.DimensionStyles.Cast<DimensionStyle>().Select(s => new D { { "name", s.Name }, { "text_height", Try(() => R(s.TextHeight)) }, { "accuracy", Try(() => s.PrimaryAccuracy.ToString()) } }).ToArray());
        }
        static Font Fnt(string n)
        {
            foreach (MsdFontType t in new[] { MsdFontType.WindowsTrueType, MsdFontType.SHX, MsdFontType.MicroStation }) try { Font f = File0.Fonts.Find(t, n); if (f != null) return f; } catch (COMException) { }
            throw new ToolError("Không có font " + n);
        }

        // ================= VE HINH =================
        static MsdFillMode Fill(D a) { return B(a, "fill") ? MsdFillMode.Filled : MsdFillMode.NotFilled; }
        static Element Line(Point3d[] v) { Point3d p = v[0], q = v[1]; return v.Length == 2 ? (Element)App.CreateLineElement2(null, ref p, ref q) : (Element)App.CreateLineElement1(null, ref v); }
        static Element Shape(Point3d[] v, MsdFillMode f) { if (Dist(v[0], v[v.Length - 1]) > 1e-9) v = v.Concat(new[] { v[0] }).ToArray(); return (Element)App.CreateShapeElement1(null, ref v, f); }
        static void FillColor(Element e, D a) { if (Has(a, "fill_color")) e.AsClosedElement().FillColor = Color(a["fill_color"]); }
        static BsplineCurve Curve0() { return (BsplineCurve)App.CreateObjectInMicroStation("MicroStationDGN.BsplineCurve"); }
        static readonly string[] FILL = { "fill:bool:Tô màu", "fill_color:any" };
        static void Draw()
        {
            T("draw_line", Mode.Write, "Vẽ đoạn thẳng.", a => Add(Line(new[] { P(a, "start"), P(a, "end") }), a), Cat("start:point!", "end:point!", SYM));
            T("draw_polyline", Mode.Write, "Vẽ đường gấp khúc (LineString), hoặc đa giác khép kín nếu closed=true.", a => { Point3d[] v = Pts(a, "points", 2); if (!B(a, "closed")) return Add(Line(v), a); Element e = Shape(v, Fill(a)); FillColor(e, a); return Add(e, a); }, Cat("points:points!", "closed:bool", FILL, SYM));
            T("draw_rectangle", Mode.Write, "Vẽ hình chữ nhật từ góc dưới trái, có thể xoay quanh góc đó.", a =>
            {
                Point3d o = P(a, "corner"); double w = N(a, "width"), h = N(a, "height"), c = Math.Cos(Rad(N(a, "angle"))), s = Math.Sin(Rad(N(a, "angle")));
                Element e = Shape(new[] { o, Pt(o.X + w * c, o.Y + w * s, o.Z), Pt(o.X + w * c - h * s, o.Y + w * s + h * c, o.Z), Pt(o.X - h * s, o.Y + h * c, o.Z) }, Fill(a)); FillColor(e, a); return Add(e, a);
            }, Cat("corner:point!", "width:num!", "height:num!", "angle:num:Góc xoay (độ)", FILL, SYM));
            T("draw_regular_polygon", Mode.Write, "Vẽ đa giác đều nội tiếp đường tròn.", a => { Point3d c = P(a, "center"); double r = N(a, "radius"), t0 = Rad(N(a, "angle", 90)); int n = Math.Max(3, I(a, "sides")); Element e = Shape(Enumerable.Range(0, n).Select(i => Pt(c.X + r * Math.Cos(t0 + 2 * Math.PI * i / n), c.Y + r * Math.Sin(t0 + 2 * Math.PI * i / n), c.Z)).ToArray(), Fill(a)); FillColor(e, a); return Add(e, a); }, Cat("center:point!", "radius:num!", "sides:int!", "angle:num:Góc đỉnh đầu tiên", FILL, SYM));
            T("draw_circle", Mode.Write, "Vẽ đường tròn hoặc elip.", a => { Point3d c = P(a, "center"); Matrix3d m = RotZ(N(a, "angle")); double r = N(a, "radius"); Element e = (Element)App.CreateEllipseElement2(null, ref c, r, N(a, "radius2", r), ref m, Fill(a)); FillColor(e, a); return Add(e, a); }, Cat("center:point!", "radius:num!", "radius2:num:Bán trục thứ hai nếu vẽ elip", "angle:num", FILL, SYM));
            T("draw_arc", Mode.Write, "Vẽ cung tròn theo tâm-bán kính-góc, hoặc qua 3 điểm.", a =>
            {
                if (Has(a, "through")) { Point3d p = P(a, "start"), q = P(a, "through"), r = P(a, "end"); return Add((Element)App.CreateArcElement3(null, ref p, ref q, ref r), a); }
                Point3d c = P(a, "center"); Matrix3d m = RotZ(0); if (!Has(a, "radius")) throw new ToolError("Cần radius, hoặc start/through/end."); return Add((Element)App.CreateArcElement2(null, ref c, N(a, "radius"), N(a, "radius"), ref m, Rad(N(a, "start_angle")), Rad(N(a, "sweep_angle", 90))), a);
            }, Cat("center:point", "radius:num", "start_angle:num:Độ, ngược chiều kim đồng hồ từ trục X", "sweep_angle:num:Độ, âm = theo chiều kim đồng hồ", "start:point", "through:point", "end:point", SYM));
            T("draw_curve", Mode.Write, "Vẽ đường cong mềm qua các điểm.", a => { Point3d[] v = Pts(a, "points", 3); var ic = (InterpolationCurve)App.CreateObjectInMicroStation("MicroStationDGN.InterpolationCurve"); ic.SetFitPoints(ref v); return Add((Element)App.CreateBsplineCurveElement2(null, ic), a); }, Cat("points:points!", SYM));
            T("draw_points", Mode.Write, "Vẽ các điểm (đường có chiều dài 0, tăng weight để dễ nhìn).", a => Pts(a, "points").Select(p => Add(Line(new[] { p, p }), a)).ToArray(), Cat("points:points!", SYM));
            T("draw_complex_chain", Mode.Write, "Vẽ chuỗi phức gồm đoạn thẳng và cung nối tiếp nhau thành một đối tượng. Mỗi đoạn: {to:[x,y]} hoặc {through:[x,y], to:[x,y]}.", a =>
            {
                Point3d cur = P(a, "start"), first = cur; var l = new List<ChainableElement>();
                foreach (object o in Arr(a, "segments")) { var s = o as D; if (s == null) throw new ToolError("segments sai định dạng."); Point3d to = P(s, "to"); if (Has(s, "through")) { Point3d q = P(s, "through"); l.Add((ChainableElement)App.CreateArcElement3(null, ref cur, ref q, ref to)); } else l.Add((ChainableElement)App.CreateLineElement2(null, ref cur, ref to)); cur = to; }
                if (B(a, "closed") && Dist(cur, first) > 1e-9) l.Add((ChainableElement)App.CreateLineElement2(null, ref cur, ref first));
                ChainableElement[] arr = l.ToArray(); if (arr.Length == 0) throw new ToolError("Chưa có đoạn nào."); if (B(a, "closed")) { Element e = (Element)Late("CreateComplexShapeElement1", arr, Fill(a)); FillColor(e, a); return Add(e, a); }
                return Add((Element)Late("CreateComplexStringElement1", new object[] { arr }), a);
            }, Cat("start:point!", "segments:objs!", "closed:bool", FILL, SYM));
            T("join_to_chain", Mode.Write, "Nối các đường rời thành chuỗi hoặc hình khép kín phức hợp.", a => { ChainableElement[] c = Pick(a).Where(e => e.IsChainableElement()).Select(e => e.AsChainableElement()).ToArray(); if (c.Length < 2) throw new ToolError("Cần ít nhất 2 đường."); var src = c.Cast<Element>().ToList(); var res = List((ElementEnumerator)Late("AssembleComplexStringsAndShapes", c, N(a, "gap", 0.001))); var ids = res.Select(e => Add(e, a)).ToArray(); if (B(a, "delete_source", true) && ids.Length > 0) foreach (Element e in src) Model.RemoveElement(e); return ids; }, Cat(SEL, "gap:num:Khe hở cho phép", "delete_source:bool:Xoá đường gốc (mặc định true)", SYM));
            T("region_boolean", Mode.Write, "Hợp, giao, trừ các vùng khép kín. Phép trừ: phần tử đầu trừ các phần tử sau.", a =>
            {
                var l = Pick(a, 2); if (l.Any(e => !e.IsClosedElement())) throw new ToolError("Tất cả phải là hình khép kín."); Element[] x = { l[0] }, y = l.Skip(1).ToArray(); ElementEnumerator en; string op = S(a, "operation").ToLowerInvariant();
                if (op == "union") en = (ElementEnumerator)Late("GetRegionUnion", x, y, null, MsdFillMode.NotFilled); else if (op == "difference") en = (ElementEnumerator)Late("GetRegionDifference", x, y, null, MsdFillMode.NotFilled); else if (op == "intersection") en = (ElementEnumerator)Late("GetRegionIntersection", x, y, null, MsdFillMode.NotFilled); else throw new ToolError("operation: union, difference, intersection");
                var r = List(en).Select(e => Add(e, a)).ToArray(); if (B(a, "delete_source") && r.Length > 0) foreach (Element e in l) Model.RemoveElement(e); return r;
            }, Cat("operation:str!:union, difference, intersection", SEL, "delete_source:bool", SYM));
            T("flood_region", Mode.Write, "Tạo vùng khép kín từ một điểm bên trong, dò theo các đường bao đang hiển thị trong view.", a => { Element[] c = new Element[0]; Point3d s = P(a, "seed"); if (Has(a, "ids")) c = Arr(a, "ids").Select(ById).ToArray(); Element e = (Element)Late("GetFloodBoundary", c, null, s, c.Length > 0 ? 0 : I(a, "view", 1), true, N(a, "tolerance", 0.001), Fill(a)); if (e == null) throw new ToolError("Không tìm được vùng khép kín quanh điểm này."); FillColor(e, a); D r = Add(e, a); r["area"] = R(e.AsClosedElement().Area()); return r; }, Cat("seed:point!", "ids:strs:Các đường bao (bỏ trống = dùng view)", "view:int", "tolerance:num", FILL, SYM));
            T("hatch", Mode.Write, "Gạch mặt cắt cho hình khép kín: nét đơn, nét chéo, hoặc rải cell.", a =>
            {
                Pattern p; double sp = N(a, "spacing", 1); if (Has(a, "cell")) p = (Pattern)App.CreateAreaPattern(sp, N(a, "spacing2", sp), Rad(N(a, "angle")), S(a, "cell"), N(a, "scale", 1)); else if (B(a, "cross")) p = (Pattern)App.CreateCrossHatchPattern(sp, N(a, "spacing2", sp), Rad(N(a, "angle", 45)), Rad(N(a, "angle", 45) + 90)); else p = (Pattern)App.CreateHatchPattern1(sp, Rad(N(a, "angle", 45)));
                Matrix3d m = RotZ(0); return Each(a, e => { if (!e.IsClosedElement()) throw new ToolError("Không phải hình khép kín."); e.AsClosedElement().SetPattern(p, ref m); Save(e); });
            }, Cat(SEL, "spacing:num:Khoảng cách nét", "spacing2:num", "angle:num:Độ, mặc định 45", "cross:bool:Nét chéo", "cell:str:Tên cell để rải", "scale:num"));
            T("remove_hatch", Mode.Write, "Bỏ gạch mặt cắt.", a => Each(a, e => { e.AsClosedElement().RemovePattern(); Save(e); }), SEL);
        }

        // ================= SUA HINH =================
        static object Xf(D a, Action<Element> f)
        {
            if (!B(a, "copy")) return Each(a, e => { f(e); Save(e); });
            var ids = new List<string>(); D r = Each(a, e => { Element c = e.Clone(); f(c); Model.AddElement(c); c.Redraw(); ids.Add(c.ID64.ToString()); }); r["new_ids"] = ids; return r;
        }
        static void Modify()
        {
            T("move_elements", Mode.Write, "Di chuyển hoặc sao chép theo vectơ.", a => { Point3d d = P(a, "offset"); return Xf(a, e => e.Move(ref d)); }, Cat(SEL, "offset:point!:[dx,dy,dz]", "copy:bool:Tạo bản sao"));
            T("rotate_elements", Mode.Write, "Xoay quanh một điểm.", a => { Point3d c = P(a, "center"); return Xf(a, e => e.RotateAboutZ(ref c, Rad(N(a, "angle")))); }, Cat(SEL, "center:point!", "angle:num!:Độ, dương = ngược chiều kim đồng hồ", "copy:bool"));
            T("scale_elements", Mode.Write, "Phóng to, thu nhỏ quanh một điểm.", a => { Point3d c = P(a, "center"); double k = N(a, "factor", 1); return Xf(a, e => e.ScaleAll(ref c, N(a, "factor_x", k), N(a, "factor_y", k), N(a, "factor_z", k))); }, Cat(SEL, "center:point!", "factor:num", "factor_x:num", "factor_y:num", "factor_z:num", "copy:bool"));
            T("mirror_elements", Mode.Write, "Đối xứng qua đường thẳng nối 2 điểm.", a => { Point3d p = P(a, "p1"), q = P(a, "p2"); return Xf(a, e => e.Mirror(ref p, ref q)); }, Cat(SEL, "p1:point!", "p2:point!", "copy:bool"));
            T("array_rectangular", Mode.Write, "Nhân bản theo hàng cột (bản gốc tính là ô đầu).", a =>
            {
                int nr = Math.Max(1, I(a, "rows", 1)), nc = Math.Max(1, I(a, "columns", 1)); if (nr * nc > 5000) throw new ToolError("Tối đa 5000 ô."); double dx = N(a, "dx"), dy = N(a, "dy"), t = Rad(N(a, "angle")); var ids = new List<string>();
                D r = Each(a, e => { for (int i = 0; i < nr; i++) for (int j = 0; j < nc; j++) { if (i + j == 0) continue; Point3d d = Pt(j * dx * Math.Cos(t) - i * dy * Math.Sin(t), j * dx * Math.Sin(t) + i * dy * Math.Cos(t)); Element c = e.Clone(); c.Move(ref d); Model.AddElement(c); c.Redraw(); ids.Add(c.ID64.ToString()); } }); r["new_ids"] = ids; return r;
            }, Cat(SEL, "rows:int!", "columns:int!", "dx:num!", "dy:num!", "angle:num"));
            T("array_polar", Mode.Write, "Nhân bản quanh tâm.", a =>
            {
                int n = Math.Min(I(a, "count"), 2000); double tot = N(a, "total_angle", 360), st = Math.Abs(tot) >= 360 ? tot / n : tot / Math.Max(1, n - 1); Point3d c0 = P(a, "center"); var ids = new List<string>();
                D r = Each(a, e => { Point3d c = c0; for (int i = 1; i < n; i++) { Element k = e.Clone(); if (B(a, "rotate_items", true)) k.RotateAboutZ(ref c, Rad(st * i)); else { Range3d g = e.Range; Point3d m = Mid(g.Low, g.High); double t = Rad(st * i), x = m.X - c.X, y = m.Y - c.Y; Point3d d = Pt(x * Math.Cos(t) - y * Math.Sin(t) - x, x * Math.Sin(t) + y * Math.Cos(t) - y); k.Move(ref d); } Model.AddElement(k); k.Redraw(); ids.Add(k.ID64.ToString()); } }); r["new_ids"] = ids; return r;
            }, Cat(SEL, "center:point!", "count:int!:Tổng số kể cả bản gốc", "total_angle:num:Mặc định 360", "rotate_items:bool"));
            T("offset_elements", Mode.Write, "Tạo đường song song. Khoảng cách dương = bên trái theo chiều vẽ, âm = bên phải; với hình tròn dương = ra ngoài.", a =>
            {
                double d = N(a, "distance"); var ids = new List<string>(); D r = Each(a, e => { Element n = Offset(e, d); n.Level = e.Level; n.Color = e.Color; n.LineWeight = e.LineWeight; n.LineStyle = e.LineStyle; Sym(n, a); Model.AddElement(n); n.Redraw(); ids.Add(n.ID64.ToString()); }); r["new_ids"] = ids; return r;
            }, Cat(SEL, "distance:num!", SYM));
            T("fillet_lines", Mode.Write, "Bo tròn góc giữa 2 đoạn thẳng, tự cắt/kéo dài đến tiếp điểm. radius=0 để nối góc nhọn.", a => Fillet(a), "id1:str!", "id2:str!", "radius:num!");
            T("extend_line", Mode.Write, "Kéo dài (dương) hoặc rút ngắn (âm) đầu đường theo khoảng cách, hoặc tới giao điểm với phần tử khác.", a =>
            {
                Element e = ById(a["id"]); Point3d[] v = Verts(e); if (v == null || e.IsClosedElement()) throw new ToolError("Chỉ dùng cho Line/LineString."); bool st = S(a, "end", "end").ToLowerInvariant() == "start"; int i = st ? 0 : v.Length - 1, j = st ? 1 : v.Length - 2; Point3d p = v[i], q = v[j], n; double L = Dist(p, q); if (L < 1e-12) throw new ToolError("Đoạn cuối có chiều dài 0."); double ux = (p.X - q.X) / L, uy = (p.Y - q.Y) / L, uz = (p.Z - q.Z) / L;
                if (Has(a, "to_id")) { Point3d f1 = Pt(q.X - ux * 1e6, q.Y - uy * 1e6, q.Z - uz * 1e6), f2 = Pt(q.X + ux * 1e6, q.Y + uy * 1e6, q.Z + uz * 1e6); Element tmp = Line(new[] { f1, f2 }); Matrix3d m = RotZ(0); Point3d[] x = ((Point3d[])tmp.AsIntersectableElement().GetIntersectionPoints(ById(a["to_id"]), ref m)).Where(k => (k.X - q.X) * ux + (k.Y - q.Y) * uy + (k.Z - q.Z) * uz > 1e-9).ToArray(); if (x.Length == 0) throw new ToolError("Không có giao điểm phía này."); n = x.OrderBy(k => Dist(k, p)).First(); }
                else { double d = N(a, "distance"); if (L + d <= 0) throw new ToolError("Rút ngắn quá chiều dài đoạn cuối."); n = Pt(p.X + ux * d, p.Y + uy * d, p.Z + uz * d); }
                e.AsVertexList().ModifyVertex(i, ref n); Save(e); return Info(e, false);
            }, "id:str!", "end:str:start hoặc end", "distance:num", "to_id:str:Kéo tới phần tử này");
            T("break_element", Mode.Write, "Cắt bỏ phần giữa 2 điểm trên đường.", a => { Element e = ById(a["id"]), x = null, y = null; Point3d p = P(a, "p1"), q = P(a, "p2"), s = Mid(p, q); e.PartialDelete(out x, out y, ref p, ref q, ref s, I(a, "view", 1)); var r = new List<D>(); if (x != null) r.Add(Add(x, null)); if (y != null) r.Add(Add(y, null)); Model.RemoveElement(e); return (object)r; }, Cat("id:str!", "p1:point!", "p2:point!", "view:int"));
            T("edit_vertices", Mode.Write, "Sửa, chèn, xoá đỉnh của line/shape. Chỉ số bắt đầu từ 1.", a =>
            {
                Element e = ById(a["id"]); if (!e.IsVertexList()) throw new ToolError("Phần tử không có danh sách đỉnh."); VertexList v = e.AsVertexList(); string act = S(a, "action").ToLowerInvariant(); int nv = Verts(e).Length, i = I(a, "index") - 1; if (i < 0 || i > (act == "insert" ? nv : nv - 1)) throw new ToolError("index từ 1 đến " + (act == "insert" ? nv + 1 : nv) + "."); switch (act) /* API danh so tu 0 */ { case "modify": { Point3d p = P(a, "point"); v.ModifyVertex(i, ref p); break; } case "insert": { Point3d p = P(a, "point"); v.InsertVertex(i, ref p); break; } case "delete": v.RemoveVertex(i); break; default: throw new ToolError("action: modify, insert, delete"); }
                Save(e); return Info(e, false);
            }, "id:str!", "action:str!:modify, insert, delete", "index:int!", "point:point");
            T("reverse_direction", Mode.Write, "Đảo chiều đường.", a => Each(a, e => { e.AsChainableElement().Reverse(); Save(e); }), SEL);
            T("change_properties", Mode.Write, "Đổi level, màu, nét, độ dày, độ trong suốt, khoá, ưu tiên hiển thị.", a => Each(a, e =>
            {
                if (Has(a, "locked") && !B(a, "locked")) { e.IsLocked = false; e.Rewrite(); }
                Sym(e, a); if (Has(a, "display_priority")) e.DisplayPriority = I(a, "display_priority"); if (Has(a, "fill_color")) { ClosedElement c = e.AsClosedElement(); c.IsFilled = true; c.FillColor = Color(a["fill_color"]); } if (Has(a, "fill") && e.IsClosedElement()) e.AsClosedElement().IsFilled = B(a, "fill"); if (B(a, "locked")) e.IsLocked = true; Save(e);
            }), Cat(SEL, SYM, "display_priority:int", "locked:bool", FILL));
            T("delete_elements", Mode.Delete, "Xoá phần tử. Mặc định khi dùng filter chỉ đếm thử; đặt confirm=true để xoá thật.", a =>
            {
                if (Has(a, "filter") && !B(a, "confirm")) { var l = Pick(a); return new D { { "would_delete", l.Count }, { "by_type", l.GroupBy(e => e.Type.ToString()).ToDictionary(g => g.Key, g => (object)g.Count()) }, { "note", "Chưa xoá gì. Gọi lại với confirm=true để xoá." } }; }
                return Each(a, e => { e.Redraw(MsdDrawingMode.Erase); Model.RemoveElement(e); });
            }, Cat(SEL, "confirm:bool:Bắt buộc khi dùng filter"));
            T("drop_elements", Mode.Write, "Phá khối: tách cell, chuỗi phức, kích thước, chữ nhiều dòng thành phần tử đơn.", a => { var ids = new List<string>(); D r = Each(a, e => { var ps = List(Dropped(e)); if (ps.Count == 0) throw new ToolError("Không phá được."); foreach (Element p in ps) { Model.AddElement(p); ids.Add(p.ID64.ToString()); } Model.RemoveElement(e); }); r["new_ids"] = ids; return r; }, SEL);
            T("group_elements", Mode.Write, "Gộp thành nhóm đồ hoạ (graphic group) hoặc bỏ nhóm.", a => { int g = B(a, "ungroup") ? 0 : App.UpdateGraphicGroupNumber(); D r = Each(a, e => { e.GraphicGroup = g; e.Rewrite(); }); r["graphic_group"] = g; return r; }, Cat(SEL, "ungroup:bool"));
            T("copy_to_model", Mode.Write, "Sao chép phần tử sang model khác trong cùng file.", a => { ModelReference m = File0.Models[S(a, "model")]; Point3d d = P(a, "offset", Pt(0, 0)); return Each(a, e => { Element c = m.CopyElement(e); if (Has(a, "offset")) { c.Move(ref d); c.Rewrite(); } }); }, Cat(SEL, "model:str!", "offset:point"));
        }
        static ElementEnumerator Dropped(Element e)
        {
            if (e.IsDroppableElement()) return e.AsDroppableElement().Drop();
            if (e.IsComplexElement()) return e.AsComplexElement().Drop();
            throw new ToolError("Loại " + e.Type + " không phá khối được.");
        }
        static Element Offset(Element e, double d)
        {
            if (e.IsEllipseElement() || e.IsArcElement())
            {
                Element c = e.Clone();
                if (e.IsEllipseElement()) { EllipseElement x = c.AsEllipseElement(); if (x.PrimaryRadius + d <= 0 || x.SecondaryRadius + d <= 0) throw new ToolError("Bán kính âm."); x.PrimaryRadius += d; x.SecondaryRadius += d; }
                else { ArcElement x = c.AsArcElement(); double k = x.SweepAngle > 0 ? -d : d; if (x.PrimaryRadius + k <= 0) throw new ToolError("Bán kính âm."); double r = x.PrimaryRadius + k; x.PrimaryRadius = r; x.SecondaryRadius = r; }
                return c;
            }
            Point3d[] v = Verts(e);
            if (v != null && v.Length > 1)
            {
                bool cl = e.IsClosedElement(); Point3d[] o = OffsetPoly(v, d, cl); return cl ? Shape(o, MsdFillMode.NotFilled) : Line(o);
            }
            BsplineCurve b = Curve0(); b.FromElement(e); Matrix3d m = RotZ(0); return (Element)App.CreateBsplineCurveElement1(null, b.Offset(-d, ref m));
        }
        // Offset duong gap khuc 2D, noi goc bang giao diem (gioi han mui nhon)
        public static Point3d[] OffsetPoly(Point3d[] v, double d, bool closed)
        {
            var p = new List<Point3d>(); foreach (Point3d q in v) if (p.Count == 0 || Dist(p[p.Count - 1], q) > 1e-9) p.Add(q);
            if (closed && p.Count > 1 && Dist(p[0], p[p.Count - 1]) < 1e-9) p.RemoveAt(p.Count - 1);
            int n = p.Count; if (n < 2) throw new ToolError("Đường quá ngắn."); var r = new List<Point3d>(); int segs = closed ? n : n - 1;
            Func<int, double[]> nor = i => { Point3d a = p[i % n], b = p[(i + 1) % n]; double L = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y)); if (L < 1e-12) return new double[] { 0, 0 }; return new[] { -(b.Y - a.Y) / L, (b.X - a.X) / L }; };
            for (int i = 0; i < n; i++)
            {
                bool first = !closed && i == 0, last = !closed && i == n - 1; double[] n1 = nor(first ? 0 : (i - 1 + segs) % segs), n2 = nor(last ? segs - 1 : i); if (first) n1 = n2; if (last) n2 = n1;
                double k = 1 + n1[0] * n2[0] + n1[1] * n2[1];
                if (k < 0.08) { r.Add(Pt(p[i].X + n1[0] * d, p[i].Y + n1[1] * d, p[i].Z)); r.Add(Pt(p[i].X + n2[0] * d, p[i].Y + n2[1] * d, p[i].Z)); }
                else r.Add(Pt(p[i].X + (n1[0] + n2[0]) * d / k, p[i].Y + (n1[1] + n2[1]) * d / k, p[i].Z));
            }
            return r.ToArray();
        }
        // Bo tron 2 duong thang: tra ve tam, tiep diem 1, tiep diem 2, dinh; k1,k2 = dau xa giu lai
        public static Point3d[] FilletCalc(Point3d a1, Point3d a2, Point3d b1, Point3d b2, double r)
        {
            double dx1 = a2.X - a1.X, dy1 = a2.Y - a1.Y, dx2 = b2.X - b1.X, dy2 = b2.Y - b1.Y, den = dx1 * dy2 - dy1 * dx2; if (Math.Abs(den) < 1e-12 * (Math.Abs(dx1) + Math.Abs(dy1)) * (Math.Abs(dx2) + Math.Abs(dy2))) throw new ToolError("Hai đường song song.");
            double t = ((b1.X - a1.X) * dy2 - (b1.Y - a1.Y) * dx2) / den; Point3d X = Pt(a1.X + t * dx1, a1.Y + t * dy1, a1.Z); Point3d ka = Dist(X, a1) > Dist(X, a2) ? a1 : a2, kb = Dist(X, b1) > Dist(X, b2) ? b1 : b2; if (r <= 0) return new[] { X, X, X, X, ka, kb };
            double la = Dist(X, ka), lb = Dist(X, kb); double ux = (ka.X - X.X) / la, uy = (ka.Y - X.Y) / la, wx = (kb.X - X.X) / lb, wy = (kb.Y - X.Y) / lb; double th = Math.Acos(Math.Max(-1, Math.Min(1, ux * wx + uy * wy))), T = r / Math.Tan(th / 2); if (T > la || T > lb) throw new ToolError("Bán kính quá lớn, tối đa " + R(Math.Min(la, lb) * Math.Tan(th / 2)));
            double bx = ux + wx, by = uy + wy, bl = Math.Sqrt(bx * bx + by * by), h = r / Math.Sin(th / 2); Point3d C = Pt(X.X + bx / bl * h, X.Y + by / bl * h, X.Z); return new[] { C, Pt(X.X + ux * T, X.Y + uy * T, X.Z), Pt(X.X + wx * T, X.Y + wy * T, X.Z), X, ka, kb };
        }
        static object Fillet(D a)
        {
            Element e1 = ById(a["id1"]), e2 = ById(a["id2"]); Point3d[] v = Verts(e1), w = Verts(e2); if (v == null || w == null || v.Length != 2 || w.Length != 2) throw new ToolError("Chỉ hỗ trợ 2 đoạn thẳng đơn (2 đỉnh)."); double r = N(a, "radius"); Point3d[] f = FilletCalc(v[0], v[1], w[0], w[1], r);
            Point3d t1 = f[1], t2 = f[2]; e1.AsVertexList().ModifyVertex(Dist(v[0], f[4]) < 1e-9 ? 1 : 0, ref t1); Save(e1); e2.AsVertexList().ModifyVertex(Dist(w[0], f[5]) < 1e-9 ? 1 : 0, ref t2); Save(e2); if (r <= 0) return "Đã nối góc.";
            Point3d c = f[0], X = f[3]; double k = Dist(c, X); Point3d m = Pt(c.X + (X.X - c.X) / k * r, c.Y + (X.Y - c.Y) / k * r, c.Z); Element arc = (Element)App.CreateArcElement3(null, ref t1, ref m, ref t2); arc.Level = e1.Level; arc.Color = e1.Color; arc.LineWeight = e1.LineWeight; arc.LineStyle = e1.LineStyle; D res = Add(arc, null); res["center"] = O(c); res["tangent_points"] = new[] { O(t1), O(t2) }; return res;
        }
    }
}
