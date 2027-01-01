// MicroStation MCP server - giao thuc MCP (stdio) + ket noi COM toi MicroStation
// Viet theo cu phap C# 5 de bien dich duoc bang csc.exe co san trong Windows.
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using Bentley.Interop.MicroStationDGN;
using MsApp = Bentley.Interop.MicroStationDGN.Application;
using D = System.Collections.Generic.Dictionary<string, object>;

namespace MstnMcp
{
    class ToolError : Exception { public ToolError(string m) : base(m) { } }
    class ImageResult { public byte[] Data; public string Mime; public object Info; }
    enum Mode { Read, Write, Delete, Code }
    class Tool { public string Name, Desc; public Mode Mode; public string[] Ps; public Func<D, object> Run; }

    // Tu thu lai khi MicroStation dang ban (RPC_E_CALL_REJECTED)
    [ComImport, Guid("00000016-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IOleMessageFilter
    {
        [PreserveSig] int HandleInComingCall(int t, IntPtr h, int tick, IntPtr info);
        [PreserveSig] int RetryRejectedCall(IntPtr h, int tick, int rejectType);
        [PreserveSig] int MessagePending(IntPtr h, int tick, int type);
    }
    class BusyFilter : IOleMessageFilter
    {
        [DllImport("ole32.dll")] static extern int CoRegisterMessageFilter(IOleMessageFilter n, out IOleMessageFilter o);
        public static void Register() { IOleMessageFilter o; CoRegisterMessageFilter(new BusyFilter(), out o); }
        public int HandleInComingCall(int t, IntPtr h, int tick, IntPtr info) { return 0; }
        public int RetryRejectedCall(IntPtr h, int tick, int rejectType) { return tick < 30000 ? 200 : -1; }
        public int MessagePending(IntPtr h, int tick, int type) { return 2; }
    }

    static class Program
    {
        public const string Version = "1.2.1";
        public static readonly Dictionary<string, Tool> Tools = new Dictionary<string, Tool>();
        public static bool ReadOnly, AllowCode;
        static Stream _out;
        static readonly JavaScriptSerializer Js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 200 };

        static bool EnvOn(string n)
        {
            string v = (Environment.GetEnvironmentVariable(n) ?? "").Trim().ToLowerInvariant();
            return v == "1" || v == "true" || v == "yes" || v == "on";
        }

        // Dung thu vien Interop co san trong ban cai MicroStation, khong dong goi kem
        public static string FindInterop()
        {
            const string rel = @"Assemblies\Bentley.Interop.MicroStationDGN.dll";
            var cand = new List<string>();
            string env = Environment.GetEnvironmentVariable("MSTN_DIR");
            if (!string.IsNullOrEmpty(env) && env.IndexOf("${") < 0) { cand.Add(Path.Combine(env, rel)); cand.Add(Path.Combine(env, "MicroStation", rel)); }
            cand.Add(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Bentley.Interop.MicroStationDGN.dll"));
            foreach (string pf in new[] { Environment.GetEnvironmentVariable("ProgramW6432"), Environment.GetEnvironmentVariable("ProgramFiles") })
            {
                if (string.IsNullOrEmpty(pf)) continue;
                string b = Path.Combine(pf, "Bentley");
                cand.Add(Path.Combine(b, "MicroStation 2025", "MicroStation", rel));
                try
                {
                    if (Directory.Exists(b)) foreach (string d in Directory.GetDirectories(b).OrderByDescending(x => x))
                        foreach (string s in Directory.GetDirectories(d)) cand.Add(Path.Combine(s, rel));
                }
                catch { }
            }
            return cand.FirstOrDefault(File.Exists);
        }

        [STAThread]
        static int Main(string[] argv)
        {
            try { return Start(); }
            catch (Exception ex) { Log(ex.ToString()); return 3; }
        }
        // Ghi loi khoi dong ra stderr (nhat ky Claude) va %LOCALAPPDATA%\\MicroStationMCP\\error.log
        static void Log(string s)
        {
            Console.Error.WriteLine("MicroStationMCP " + Version + ": " + s);
            try { string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MicroStationMCP"); Directory.CreateDirectory(d); File.AppendAllText(Path.Combine(d, "error.log"), DateTime.Now.ToString("s") + " " + s + "\r\n"); } catch (Exception) { }
        }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static int Start()
        {
            AppDomain.CurrentDomain.AssemblyResolve += delegate(object s, ResolveEventArgs e)
            {
                if (!e.Name.StartsWith("Bentley.Interop.MicroStationDGN")) return null;
                string p = FindInterop();
                return p == null ? null : Assembly.LoadFrom(p);
            };
            ReadOnly = EnvOn("MSTN_MCP_READONLY"); AllowCode = EnvOn("MSTN_MCP_ALLOW_CODE");
            Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
            if (FindInterop() == null) { Console.Error.WriteLine("Khong tim thay Bentley.Interop.MicroStationDGN.dll. Dat bien MSTN_DIR tro toi thu muc cai MicroStation."); return 2; }
            return Serve();
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static int Serve()
        {
            try { BusyFilter.Register(); } catch { }
            Api.RegisterAll();
            _out = Console.OpenStandardOutput();
            var q = new BlockingCollection<string>();
            var th = new Thread(delegate()
            {
                var rd = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
                string line;
                while ((line = rd.ReadLine()) != null) if (line.Trim().Length > 0) q.Add(line);
                q.CompleteAdding();
            });
            th.IsBackground = true; th.Start();
            foreach (string line in q.GetConsumingEnumerable()) Handle(line);
            return 0;
        }

        static void Send(object o)
        {
            byte[] b = new UTF8Encoding(false).GetBytes(Js.Serialize(o) + "\n");
            _out.Write(b, 0, b.Length); _out.Flush();
        }

        static void Handle(string line)
        {
            D m; object id = null;
            try { m = Js.DeserializeObject(line) as D; }
            catch { Send(new D { { "jsonrpc", "2.0" }, { "id", null }, { "error", new D { { "code", -32700 }, { "message", "Parse error" } } } }); return; }
            if (m == null || !m.ContainsKey("method")) return;
            bool hasId = m.TryGetValue("id", out id);
            string method = m["method"] as string;
            object po; m.TryGetValue("params", out po); D p = po as D ?? new D();
            if (!hasId) return;
            object res = null;
            if (method == "initialize")
            {
                object pv; p.TryGetValue("protocolVersion", out pv);
                res = new D { { "protocolVersion", pv ?? "2025-06-18" }, { "capabilities", new D { { "tools", new D() } } },
                    { "serverInfo", new D { { "name", "microstation" }, { "version", Version } } }, { "instructions", Api.Instructions } };
            }
            else if (method == "ping") res = new D();
            else if (method == "tools/list") res = new D { { "tools", Tools.Values.Where(Visible).Select(Schema).ToArray() } };
            else if (method == "tools/call")
            {
                object n, a; p.TryGetValue("name", out n); p.TryGetValue("arguments", out a);
                res = CallTool(n as string, a as D ?? new D());
            }
            else { Send(new D { { "jsonrpc", "2.0" }, { "id", id }, { "error", new D { { "code", -32601 }, { "message", "Method not found: " + method } } } }); return; }
            Send(new D { { "jsonrpc", "2.0" }, { "id", id }, { "result", res } });
        }

        static bool Visible(Tool t) { return !(ReadOnly && t.Mode != Mode.Read) && !(t.Mode == Mode.Code && !AllowCode); }

        static readonly HashSet<string> NoSplit = new HashSet<string> { "undo", "redo", "undo_mark", "send_keyin", "batch" };
        public static object RunTool(string name, D args)
        {
            Tool t;
            if (name == null || !Tools.TryGetValue(name, out t)) throw new ToolError("Không có công cụ: " + name);
            if (t.Mode == Mode.Code && !AllowCode) throw new ToolError("Chạy mã đang tắt. Bật 'Cho phép chạy mã' trong phần cài đặt tiện ích nếu cần.");
            if (!Visible(t)) throw new ToolError("Đang ở chế độ chỉ đọc, không dùng được: " + name);
            foreach (string ps in t.Ps)
            {
                string[] f = ps.Split(new[] { ':' }, 3);
                object v;
                if (f[1].EndsWith("!") && (!args.TryGetValue(f[0], out v) || v == null)) throw new ToolError("Thiếu tham số bắt buộc: " + f[0]);
            }
            foreach (string k in args.Keys)
                if (!t.Ps.Any(ps => ps.Split(':')[0] == k)) throw new ToolError("Tham số lạ '" + k + "' cho " + name + ". Hợp lệ: " + string.Join(", ", t.Ps.Select(ps => ps.Split(':')[0])));
            if (t.Mode != Mode.Read && !NoSplit.Contains(name)) Api.NewUndoStep();
            return t.Run(args);
        }

        static D CallTool(string name, D args)
        {
            string text; bool err = false; var content = new List<object>();
            try
            {
                object r = RunTool(name, args);
                var img = r as ImageResult;
                if (img != null) { content.Add(new D { { "type", "image" }, { "data", Convert.ToBase64String(img.Data) }, { "mimeType", img.Mime } }); r = img.Info; }
                text = r is string ? (string)r : Js.Serialize(r);
            }
            catch (Exception ex) { err = true; text = Explain(ex); }
            content.Add(new D { { "type", "text" }, { "text", text } });
            var res = new D { { "content", content } };
            if (err) res["isError"] = true;
            return res;
        }

        public static string Explain(Exception ex)
        {
            while (ex is TargetInvocationException && ex.InnerException != null) ex = ex.InnerException;
            if (ex is ToolError) return "Lỗi: " + ex.Message;
            var ce = ex as COMException;
            if (ce != null)
            {
                uint hr = (uint)ce.ErrorCode;
                if (hr == 0x800706BA || hr == 0x800706BE || hr == 0x80010108) { Api.Reset(); return "Lỗi: mất kết nối với MicroStation (đã đóng hoặc bị treo). Hãy mở lại rồi gọi lại công cụ."; }
                if (hr == 0x80010001 || hr == 0x8001010A) return "Lỗi: MicroStation đang bận, thường do có hộp thoại đang mở. Hãy đóng hộp thoại rồi thử lại.";
                return "Lỗi MicroStation 0x" + hr.ToString("X8") + ": " + ce.Message;
            }
            return "Lỗi " + ex.GetType().Name + ": " + ex.Message;
        }

        static object Schema(Tool t)
        {
            var props = new D(); var req = new List<string>();
            foreach (string ps in t.Ps)
            {
                string[] f = ps.Split(new[] { ':' }, 3);
                string ty = f[1]; bool r = ty.EndsWith("!"); ty = ty.TrimEnd('!');
                D s;
                switch (ty)
                {
                    case "str": s = new D { { "type", "string" } }; break;
                    case "num": s = new D { { "type", "number" } }; break;
                    case "int": s = new D { { "type", "integer" } }; break;
                    case "bool": s = new D { { "type", "boolean" } }; break;
                    case "point": s = new D { { "type", "array" }, { "items", new D { { "type", "number" } } }, { "minItems", 2 }, { "maxItems", 3 } }; break;
                    case "points": s = new D { { "type", "array" }, { "items", new D { { "type", "array" }, { "items", new D { { "type", "number" } } } } } }; break;
                    case "nums": s = new D { { "type", "array" }, { "items", new D { { "type", "number" } } } }; break;
                    case "strs": s = new D { { "type", "array" }, { "items", new D { { "type", "string" } } } }; break;
                    case "rows": s = new D { { "type", "array" }, { "items", new D { { "type", "array" }, { "items", new D { { "type", "string" } } } } } }; break;
                    case "objs": s = new D { { "type", "array" }, { "items", new D { { "type", "object" } } } }; break;
                    case "obj": s = new D { { "type", "object" } }; break;
                    case "any": s = new D(); break;
                    default: throw new Exception("bad type " + ps);
                }
                if (f.Length > 2) s["description"] = f[2];
                props[f[0]] = s; if (r) req.Add(f[0]);
            }
            var sch = new D { { "type", "object" }, { "properties", props } };
            if (req.Count > 0) sch["required"] = req;
            return new D { { "name", t.Name }, { "description", t.Desc }, { "inputSchema", sch },
                { "annotations", new D { { "readOnlyHint", t.Mode == Mode.Read }, { "destructiveHint", t.Mode == Mode.Delete || t.Mode == Mode.Code } } } };
        }
    }

    // ===== Ham dung chung =====
    static partial class Api
    {
        static MsApp _app;
        public static void Reset() { _app = null; }

        static MsApp App
        {
            get
            {
                if (_app != null) { try { string v = _app.Version; return _app; } catch (COMException) { _app = null; } catch (InvalidComObjectException) { _app = null; } }
                Exception last = null;
                try { _app = ((ApplicationObjectConnector)Marshal.GetActiveObject("MicroStationDGN.ApplicationObjectConnector")).Application; } catch (Exception e) { last = e; }
                if (_app == null) try { _app = (MsApp)Marshal.GetActiveObject("MicroStationDGN.Application"); } catch (Exception e) { last = e; }
                if (_app == null) throw new ToolError("Chưa kết nối được MicroStation. Hãy mở MicroStation 2025 và một file DGN; nếu MicroStation chạy bằng quyền Administrator thì Claude cũng phải cùng quyền. Chi tiết: " + (last == null ? "" : last.Message));
                return _app;
            }
        }
        static DesignFile File0 { get { if (!App.HasActiveDesignFile) throw new ToolError("Chưa mở bản vẽ nào trong MicroStation."); return _app.ActiveDesignFile; } }
        static ModelReference Model { get { DesignFile f = File0; return _app.ActiveModelReference; } }

        static void T(string name, Mode mode, string desc, Func<D, object> run, params string[] ps)
        { Program.Tools.Add(name, new Tool { Name = name, Mode = mode, Desc = desc, Run = run, Ps = ps }); }
        static string[] Cat(params object[] parts)
        {
            var l = new List<string>();
            foreach (object p in parts) { if (p is string) l.Add((string)p); else l.AddRange((string[])p); }
            return l.ToArray();
        }

        // --- doc tham so ---
        static bool Has(D a, string k) { object v; return a.TryGetValue(k, out v) && v != null; }
        static object Get(D a, string k) { object v; a.TryGetValue(k, out v); return v; }
        static string S(D a, string k, string d = null) { return Has(a, k) ? Convert.ToString(a[k], CultureInfo.InvariantCulture) : d; }
        static double N(D a, string k, double d = 0) { return Has(a, k) ? ToD(a[k]) : d; }
        static int I(D a, string k, int d = 0) { return Has(a, k) ? (int)Math.Round(ToD(a[k])) : d; }
        static bool B(D a, string k, bool d = false) { if (!Has(a, k)) return d; object v = a[k]; return v is bool ? (bool)v : Convert.ToString(v).ToLowerInvariant() == "true"; }
        static double ToD(object v)
        {
            if (v is string) { double r; if (double.TryParse((string)v, NumberStyles.Float, CultureInfo.InvariantCulture, out r)) return r; throw new ToolError("Không phải số: " + v); }
            return Convert.ToDouble(v, CultureInfo.InvariantCulture);
        }
        static object[] Arr(D a, string k) { object v = Get(a, k); if (v == null) return new object[0]; var l = v as IEnumerable; if (l == null || v is string) return new[] { v }; return l.Cast<object>().ToArray(); }
        static string[] Strs(D a, string k) { return Arr(a, k).Select(x => Convert.ToString(x, CultureInfo.InvariantCulture)).ToArray(); }
        static Point3d Pt(double x, double y, double z = 0) { return new Point3d { X = x, Y = y, Z = z }; }
        static Point3d ToPt(object v)
        {
            var l = v as IEnumerable; if (l == null || v is string) throw new ToolError("Điểm phải có dạng [x, y] hoặc [x, y, z].");
            double[] d = l.Cast<object>().Select(ToD).ToArray(); if (d.Length < 2) throw new ToolError("Điểm cần ít nhất 2 toạ độ.");
            return Pt(d[0], d[1], d.Length > 2 ? d[2] : 0);
        }
        static Point3d P(D a, string k) { if (!Has(a, k)) throw new ToolError("Thiếu điểm: " + k); return ToPt(a[k]); }
        static Point3d P(D a, string k, Point3d d) { return Has(a, k) ? ToPt(a[k]) : d; }
        static Point3d[] Pts(D a, string k, int min = 1) { var r = Arr(a, k).Select(ToPt).ToArray(); if (r.Length < min) throw new ToolError(k + " cần ít nhất " + min + " điểm."); return r; }
        static double Rad(double deg) { return deg * Math.PI / 180; }
        static double Deg(double r) { return r * 180 / Math.PI; }
        static Matrix3d RotZ(double deg)
        {
            double c = Math.Cos(Rad(deg)), s = Math.Sin(Rad(deg));
            return new Matrix3d { RowX = Pt(c, -s, 0), RowY = Pt(s, c, 0), RowZ = Pt(0, 0, 1) };
        }
        static double AngleOf(Matrix3d m) { return Deg(Math.Atan2(m.RowY.X, m.RowX.X)); }
        static double Dist(Point3d a, Point3d b) { return Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y) + (a.Z - b.Z) * (a.Z - b.Z)); }
        static Point3d Mid(Point3d a, Point3d b) { return Pt((a.X + b.X) / 2, (a.Y + b.Y) / 2, (a.Z + b.Z) / 2); }
        static double[] O(Point3d p) { return new[] { R(p.X), R(p.Y), R(p.Z) }; }
        static double R(double v) { return double.IsNaN(v) || double.IsInfinity(v) ? 0 : Math.Round(v, 6); }
        static object Try(Func<object> f) { try { return f(); } catch { return null; } }
        static TE En<TE>(string s, TE def) where TE : struct
        {
            if (string.IsNullOrEmpty(s)) return def; TE r;
            if (Enum.TryParse(s, true, out r) && Enum.IsDefined(typeof(TE), r)) return r;
            throw new ToolError("Giá trị '" + s + "' không hợp lệ. Chọn một trong: " + string.Join(", ", Enum.GetNames(typeof(TE))));
        }
        static bool Wild(string s, string pat)
        {
            return System.Text.RegularExpressions.Regex.IsMatch(s ?? "", "^" + System.Text.RegularExpressions.Regex.Escape(pat).Replace(@"\*", ".*").Replace(@"\?", ".") + "$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }
        static bool ContainsCI(string s, string sub) { return (s ?? "").IndexOf(sub, StringComparison.OrdinalIgnoreCase) >= 0; }

        // --- level / mau / kieu net ---
        static Level FindLevel(string name, bool create = false)
        {
            DesignFile f = File0;
            foreach (Level l in f.Levels) if (string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase)) return l;
            if (!create) throw new ToolError("Không có level '" + name + "'. Dùng list_levels để xem, hoặc create_level để tạo.");
            Level n = f.AddNewLevel(name); f.RewriteLevels(); return n;
        }
        static int Color(object v)
        {
            string s = Convert.ToString(v, CultureInfo.InvariantCulture).Trim();
            if (s.Equals("bylevel", StringComparison.OrdinalIgnoreCase)) return App.ByLevelColor();
            if (s.Equals("bycell", StringComparison.OrdinalIgnoreCase)) return App.ByCellColor();
            if (s.StartsWith("#") && s.Length == 7) { int h = Convert.ToInt32(s.Substring(1), 16); return Model.InternalColorFromRGBColor(((h >> 16) & 255) | (h & 0xFF00) | ((h & 255) << 16)); }
            int n; if (int.TryParse(s, out n)) return n;
            throw new ToolError("Màu phải là số 0-255, '#RRGGBB', 'bylevel' hoặc 'bycell'.");
        }
        static LineStyle Style(string s)
        {
            if (s.Equals("bylevel", StringComparison.OrdinalIgnoreCase)) return App.ByLevelLineStyle();
            if (s.Equals("bycell", StringComparison.OrdinalIgnoreCase)) return App.ByCellLineStyle();
            LineStyles ls = File0.LineStyles; LineStyle r = null;
            try { r = ls.Find(s); } catch { }
            if (r == null) try { r = ls[s]; } catch { }
            if (r == null) throw new ToolError("Không có kiểu nét '" + s + "'. Dùng list_line_styles.");
            return r;
        }
        static int Weight(object v) { string s = Convert.ToString(v, CultureInfo.InvariantCulture); if (s.Equals("bylevel", StringComparison.OrdinalIgnoreCase)) return App.ByLevelLineWeight(); return (int)ToD(v); }

        static readonly string[] SYM = {
            "level:str:Tên level (tự tạo nếu chưa có). Bỏ trống = level hiện hành",
            "color:any:Màu 0-255, '#RRGGBB' hoặc 'bylevel'", "weight:any:Độ dày nét 0-31 hoặc 'bylevel'",
            "line_style:str:Tên kiểu nét, ví dụ '0'-'7', 'bylevel'", "transparency:num:Độ trong suốt 0-1",
            "element_class:str:Primary hoặc Construction", "graphic_group:int:Số nhóm đồ hoạ" };
        static void Sym(Element e, D a)
        {
            if (Has(a, "level")) e.Level = FindLevel(S(a, "level"), true);
            if (Has(a, "color")) e.Color = Color(a["color"]);
            if (Has(a, "weight")) e.LineWeight = Weight(a["weight"]);
            if (Has(a, "line_style")) e.LineStyle = Style(S(a, "line_style"));
            if (Has(a, "transparency")) e.Transparency = N(a, "transparency");
            if (Has(a, "element_class")) e.Class = En(S(a, "element_class"), MsdElementClass.Primary);
            if (Has(a, "graphic_group")) e.GraphicGroup = I(a, "graphic_group");
        }
        static D Add(Element e, D a) { if (a != null) Sym(e, a); Model.AddElement(e); e.Redraw(); return Brief(e); }
        static D Brief(Element e) { return new D { { "id", e.ID64.ToString() }, { "type", e.Type.ToString() } }; }

        static List<Element> List(ElementEnumerator en) { var l = new List<Element>(); if (en == null) return l; en.Reset(); while (en.MoveNext()) l.Add(en.Current); return l; }

        static Element ById(object id)
        {
            long n; if (!long.TryParse(Convert.ToString(id, CultureInfo.InvariantCulture), out n)) throw new ToolError("ID không hợp lệ: " + id);
            Element e = null; try { e = Model.GetElementByID64(n); } catch (COMException) { }
            if (e == null) throw new ToolError("Không tìm thấy phần tử ID " + n + " trong model hiện hành.");
            return e;
        }

        // --- chon doi tuong ---
        static readonly string[] FILTER = {
            "types:strs:Loại: Line, LineString, Shape, Arc, Ellipse, Text, TextNode, CellHeader, SharedCell, ComplexString, ComplexShape, Dimension, BsplineCurve, Tag...",
            "levels:strs:Tên level, dùng được * và ?", "color:any:Màu", "weight:int:Độ dày", "cell_name:str:Tên cell (dùng được *)",
            "text:str:Chữ có chứa chuỗi này", "range:points:Khung [[xmin,ymin],[xmax,ymax]]", "graphic_group:int:Số nhóm đồ hoạ" };
        static readonly string[] SEL = {
            "ids:strs:Danh sách ID phần tử", "selection:bool:Dùng các đối tượng đang được chọn trong MicroStation", "fence:bool:Dùng các đối tượng trong fence",
            "filter:obj:Lọc theo {types, levels, color, weight, cell_name, text, range, graphic_group}; {} = toàn bộ model" };

        static List<Element> Scan(D f, int max)
        {
            var ok = new HashSet<string>(FILTER.Select(x => x.Split(':')[0]));
            foreach (string k in f.Keys) if (!ok.Contains(k)) throw new ToolError("Bộ lọc không có khoá '" + k + "'. Hợp lệ: " + string.Join(", ", ok));
            var sc = (ElementScanCriteria)App.CreateObjectInMicroStation("MicroStationDGN.ElementScanCriteria");
            sc.ExcludeNonGraphical();
            // Loc theo chu/cell ma khong noi loai: chi quet dung loai, tranh hoi COM tung duong net
            if (!Has(f, "types") && (Has(f, "text") || Has(f, "cell_name"))) f = new D(f) { { "types", Has(f, "text") ? new object[] { "Text", "TextNode", "Tag" } : new object[] { "CellHeader", "SharedCell" } } };
            if (Has(f, "types")) { sc.ExcludeAllTypes(); foreach (string t in Strs(f, "types")) sc.IncludeType(ElType(t)); }
            if (Has(f, "levels"))
            {
                sc.ExcludeAllLevels(); string[] ps = Strs(f, "levels"); int n = 0;
                foreach (Level l in File0.Levels) { string ln = l.Name; if (ps.Any(p => Wild(ln, p))) { sc.IncludeLevel(l); n++; } }
                if (n == 0) throw new ToolError("Không có level nào khớp: " + string.Join(", ", ps));
            }
            if (Has(f, "color")) { sc.ExcludeAllColors(); sc.IncludeColor(Color(f["color"])); }
            if (Has(f, "weight")) { sc.ExcludeAllLineWeights(); sc.IncludeLineWeight(I(f, "weight")); }
            if (Has(f, "graphic_group")) sc.IncludeOnlyGraphicGroup(I(f, "graphic_group"));
            if (Has(f, "range"))
            {
                Point3d[] p = Pts(f, "range", 2);
                double lo = -1e9, hi = 1e9; if (Math.Abs(p[0].Z - p[1].Z) > 1e-9) { lo = Math.Min(p[0].Z, p[1].Z); hi = Math.Max(p[0].Z, p[1].Z); }
                Range3d r = App.Range3dFromXYZXYZ(Math.Min(p[0].X, p[1].X), Math.Min(p[0].Y, p[1].Y), Model.Is3D ? lo : 0, Math.Max(p[0].X, p[1].X), Math.Max(p[0].Y, p[1].Y), Model.Is3D ? hi : 0);
                sc.IncludeOnlyWithinRange(ref r);
            }
            string cell = S(f, "cell_name"), text = S(f, "text");
            var res = new List<Element>(); ElementEnumerator en = Model.Scan(sc);
            while (en.MoveNext())
            {
                Element e = en.Current;
                if (cell != null && !Wild(CellName(e), cell)) continue;
                if (text != null && !ContainsCI(TextOf(e), text)) continue;
                res.Add(e); if (res.Count >= max) break;
            }
            return res;
        }
        static MsdElementType ElType(string t)
        {
            switch (t.ToLowerInvariant()) { case "cell": return MsdElementType.CellHeader; case "circle": return MsdElementType.Ellipse; case "polyline": return MsdElementType.LineString; case "polygon": return MsdElementType.Shape; }
            return En(t, MsdElementType.Line);
        }
        static List<Element> Pick(D a, int min = 1, int max = 100000)
        {
            List<Element> l; int n = 0;
            foreach (string k in new[] { "ids", "selection", "fence", "filter" }) if (Has(a, k) && !(a[k] is bool && !(bool)a[k])) n++;
            if (n != 1) throw new ToolError("Hãy chỉ định đúng một cách chọn: ids, selection, fence hoặc filter.");
            if (Has(a, "ids")) l = Arr(a, "ids").Select(ById).ToList();
            else if (B(a, "selection")) l = List(Model.GetSelectedElements());
            else if (B(a, "fence")) { if (!File0.Fence.IsDefined) throw new ToolError("Chưa có fence."); l = List(File0.Fence.GetContents(false, false)); }
            else { var f = a["filter"] as D; if (f == null) throw new ToolError("filter phải là object."); l = Scan(f, max); }
            if (l.Count < min) throw new ToolError(l.Count == 0 ? "Không có phần tử nào khớp." : "Cần ít nhất " + min + " phần tử, chỉ có " + l.Count + ".");
            return l;
        }
        // Ap dung mot thao tac cho nhieu phan tu, gom loi tung phan tu
        static D Each(D a, Action<Element> act)
        {
            var els = Pick(a); int ok = 0; var errs = new List<object>();
            foreach (Element e in els)
            {
                try { act(e); ok++; }
                catch (Exception ex) { if (errs.Count < 20) errs.Add(new D { { "id", Try(() => e.ID64.ToString()) }, { "error", Program.Explain(ex) } }); }
            }
            var r = new D { { "matched", els.Count }, { "done", ok } };
            if (errs.Count > 0) r["errors"] = errs;
            if (ok == 0) throw new ToolError("Không xử lý được phần tử nào. " + ((D)errs[0])["error"]);
            return r;
        }
        static void Save(Element e) { e.Rewrite(); e.Redraw(); }

        // --- mo ta phan tu ---
        static string TextOf(Element e)
        {
            if (e.IsTextElement()) return e.AsTextElement().Text;
            if (e.IsTextNodeElement()) { TextNodeElement n = e.AsTextNodeElement(); var l = new List<string>(); for (int i = 1; i <= n.TextLinesCount; i++) l.Add(n.get_TextLine(i)); return string.Join("\n", l); }
            if (e.IsTagElement()) return Convert.ToString(Try(() => e.AsTagElement().Value));
            return null;
        }
        static string CellName(Element e) { if (e.IsCellElement()) return e.AsCellElement().Name; if (e.IsSharedCellElement()) return e.AsSharedCellElement().Name; return null; }
        static Point3d[] Verts(Element e)
        {
            if (e.IsVertexList()) return (Point3d[])e.AsVertexList().GetVertices();
            return null;
        }
        static double? Len(Element e)
        {
            if (e.IsClosedElement()) return e.AsClosedElement().Perimeter();
            if (e.IsChainableElement()) return e.AsChainableElement().Length;
            return null;
        }
        static D Info(Element e, bool full)
        {
            D d = Brief(e);
            d["level"] = Try(() => e.Level == null ? null : e.Level.Name);
            string t = TextOf(e); if (t != null) d["text"] = t;
            string cn = CellName(e); if (cn != null) { d["cell"] = cn; d["origin"] = Try(() => e.IsCellElement() ? O(e.AsCellElement().Origin) : O(e.AsSharedCellElement().Origin)); }
            if (e.IsTextElement()) d["origin"] = Try(() => O(e.AsTextElement().get_Origin()));
            if (e.IsTextNodeElement()) d["origin"] = Try(() => O(e.AsTextNodeElement().Origin));
            if (e.IsArcElement()) { ArcElement x = e.AsArcElement(); d["center"] = O(x.CenterPoint); d["radius"] = R(x.PrimaryRadius); d["start"] = O(x.StartPoint); d["end"] = O(x.EndPoint); d["sweep_deg"] = R(Deg(x.SweepAngle)); }
            else if (e.IsEllipseElement()) { EllipseElement x = e.AsEllipseElement(); d["center"] = O(x.CenterPoint); d["radius"] = R(x.PrimaryRadius); if (!x.IsCircular) d["radius2"] = R(x.SecondaryRadius); }
            Point3d[] v = Try(() => Verts(e)) as Point3d[];
            if (v == null && (e.IsComplexShapeElement() || e.IsComplexStringElement()))
            {
                v = Try(() => e.IsComplexShapeElement() ? e.AsComplexShapeElement().ConstructVertexList(0.001) : e.AsComplexStringElement().ConstructVertexList(0.001)) as Point3d[];
                if (v != null) d["vertices_note"] = "cung cong duoc chia thanh doan thang, sai so 0.001";
            }
            if (v != null) { int m = full ? 5000 : 10; d["vertices"] = v.Take(m).Select(O).ToArray(); if (v.Length > m) d["vertex_count"] = v.Length; }
            object len = Try(() => Len(e)); if (len != null) d["length"] = R((double)len);
            if (e.IsClosedElement()) d["area"] = Try(() => R(e.AsClosedElement().Area()));
            if (!full) return d;
            d["color"] = Try(() => e.Color); d["weight"] = Try(() => e.LineWeight); d["line_style"] = Try(() => e.LineStyle.Name);
            d["class"] = Try(() => e.Class.ToString()); d["graphic_group"] = Try(() => e.GraphicGroup); d["locked"] = Try(() => e.IsLocked);
            d["transparency"] = Try(() => e.Transparency); d["modified"] = Try(() => e.DateLastModified.ToString("s"));
            d["range"] = Try(() => new[] { O(e.Range.Low), O(e.Range.High) });
            if (e.IsTextElement()) { TextElement x = e.AsTextElement(); d["text_style"] = Try(() => TsInfo(x.TextStyle)); d["angle_deg"] = Try(() => R(AngleOf(x.get_Rotation()))); }
            if (e.IsCellElement()) { CellElement x = e.AsCellElement(); d["angle_deg"] = Try(() => R(AngleOf(x.Rotation))); d["scale"] = Try(() => O(x.Scale)); }
            if (e.IsSharedCellElement()) { SharedCellElement x = e.AsSharedCellElement(); d["angle_deg"] = Try(() => R(AngleOf(x.Rotation))); d["scale"] = Try(() => O(x.Scale)); }
            if (e.IsClosedElement()) { ClosedElement x = e.AsClosedElement(); d["perimeter"] = Try(() => R(x.Perimeter())); d["centroid"] = Try(() => O(x.Centroid())); d["filled"] = Try(() => x.IsFilled); d["hatched"] = Try(() => x.HasPattern()); }
            if (e.IsDimensionElement()) { DimensionElement x = e.AsDimensionElement(); d["dim_type"] = Try(() => x.DimensionType.ToString()); d["values"] = Try(() => Enumerable.Range(1, x.SegmentsCount).Select(i => R((double)typeof(DimensionElement).GetProperty("ActualValue").GetValue(x, new object[] { i }))).ToArray()); }
            if (e.IsSmartSolidElement) d["volume"] = Try(() => R(e.AsSmartSolidElement.ComputeVolume()));
            if (e.HasAnyTags) d["tags"] = Try(() => TagsOf(e));
            return d;
        }
        static D TsInfo(TextStyle t)
        {
            return new D { { "name", Try(() => t.Name) }, { "font", Try(() => t.Font.Name) }, { "height", Try(() => R(t.Height)) }, { "width", Try(() => R(t.Width)) },
                { "bold", Try(() => t.IsBold) }, { "italic", Try(() => t.IsItalic) }, { "justification", Try(() => t.Justification.ToString()) } };
        }
        static object TagsOf(Element e)
        {
            return ((TagElement[])e.GetTags()).Select(g => new D { { "set", g.TagSetName }, { "tag", g.TagDefinitionName }, { "value", Convert.ToString(g.Value, CultureInfo.InvariantCulture) } }).ToArray();
        }
        // Mang phan tu truyen "ref" qua ranh gioi tien trinh lam MicroStation loi (RPC_E_SERVERFAULT) hoac treo.
        // Goi muon qua IDispatch, truyen mang theo gia tri thi dung.
        // Neu khong tach lenh, MicroStation gom moi thay doi vao mot buoc va "undo" se xoa tat ca
        public static void NewUndoStep() { try { App.CommandState.StartDefaultCommand(); } catch (COMException) { } }
        static object Late(string method, params object[] args)
        {
            try { return App.GetType().InvokeMember(method, BindingFlags.InvokeMethod, null, App, args.Select(x => x ?? new DispatchWrapper(null)).ToArray(), CultureInfo.InvariantCulture); }
            catch (TargetInvocationException ex) { if (ex.InnerException != null) throw ex.InnerException; throw; }
        }
        static Element Obj(string progId) { return (Element)App.CreateObjectInMicroStation(progId); }
        static View Vw(D a) { int i = I(a, "view", 1); if (i < 1 || i > 8) throw new ToolError("view từ 1 đến 8."); return File0.Views[i]; }
    }
}
