using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Text;
using System.Threading;

// Small log in %LOCALAPPDATA%\WorkMode, for when something looks wrong.
static class Note
{
    public static string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WorkMode");
    public static void Write(string t)
    {
        try
        {
            Directory.CreateDirectory(Dir); string f = Path.Combine(Dir, "log.txt");
            if (File.Exists(f) && new FileInfo(f).Length > 300000) File.Delete(f);
            File.AppendAllText(f, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " [" + Process.GetCurrentProcess().Id + "] " + t + "\r\n");
        }
        catch (Exception) { }
    }
}

static class Ini
{
    public static Dictionary<string, string> Read(string file, string[] keys)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!File.Exists(file)) return d;
            foreach (string raw in File.ReadAllLines(file))
            {
                string line = raw.Trim(); int i = line.IndexOf('=');
                if (line == "" || line[0] == ';' || line[0] == '#' || line[0] == '[') continue;
                string key = i > 0 ? line.Substring(0, i).Trim().ToLowerInvariant() : line;
                if (i <= 0 || !keys.Contains(key)) { Note.Write(Path.GetFileName(file) + ": not understood: " + line); continue; }
                d[key] = line.Substring(i + 1).Trim().Trim('"');
            }
        }
        catch (Exception e) { Note.Write(Path.GetFileName(file) + " could not be read: " + e.Message); }
        return d;
    }

    // Every program in this folder may be ended, so a folder that holds anything else is refused.
    public static string SafeRoot(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathRooted(folder)) return "";
        string root = Path.GetFullPath(folder).TrimEnd('\\') + "\\";
        if (!Directory.Exists(root)) return "";
        var keep = new[] { Environment.SpecialFolder.Windows, Environment.SpecialFolder.System, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.UserProfile }
            .Select(f => Environment.GetFolderPath(f)).Concat(new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"), AppDomain.CurrentDomain.BaseDirectory });
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";
        if (root.StartsWith(windows, StringComparison.OrdinalIgnoreCase) || keep.Any(p => (p.TrimEnd('\\') + "\\").StartsWith(root, StringComparison.OrdinalIgnoreCase)))
        { Note.Write("this folder is refused, it holds too much: " + root); return ""; }
        return root;
    }

    // Folders that Windows Defender may skip in Work mode, separated by ";". Folders where downloads and other strangers land are refused.
    public static List<string> SkipFolders(string text)
    {
        var l = new List<string>(); string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var never = new[] { Path.Combine(home, "Downloads"), Path.Combine(home, @"AppData\Local\Temp"), Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.Startup) };
        foreach (string part in text.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string root = ""; try { root = SafeRoot(part.Trim().Trim('"')); } catch (Exception e) { Note.Write("defender_skip: " + e.Message); }
            if (root == "" || never.Any(p => p != "" && (p.TrimEnd('\\') + "\\").StartsWith(root, StringComparison.OrdinalIgnoreCase))) { Note.Write("defender_skip: this folder is not used: " + part); continue; }
            root = root.TrimEnd('\\'); if (!l.Contains(root, StringComparer.OrdinalIgnoreCase)) l.Add(root);
        }
        return l;
    }
}

// ---------------------------------------------------------------- state file

// A file that is replaced as a whole and keeps the version before it as ".bak", so a power loss cannot lose it.
static class SafeFile
{
    // Null when it does not exist or cannot be read.
    public static string Read(string path)
    {
        for (int i = 0; i < 5; i++)
        {
            try
            {
                if (!File.Exists(path)) return null;
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var r = new StreamReader(fs)) return r.ReadToEnd();
            }
            catch (IOException) { Thread.Sleep(40); }
        }
        return null;
    }

    public static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)); string tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create))
        {
            byte[] b = new UTF8Encoding(false).GetBytes(text);
            fs.Write(b, 0, b.Length);
            fs.Flush(true);
        }
        for (int i = 0; ; i++)
        {
            try
            {
                if (File.Exists(path)) File.Replace(tmp, path, path + ".bak", true); else File.Move(tmp, path);
                return;
            }
            catch (IOException) { if (i == 20) throw; Thread.Sleep(50); }
        }
    }
}

// Written by the engine (engine\Engine.cs). The dashboard only reads it.
class State
{
    public const string Off = "off", TurningOn = "turning_on", On = "on", TurningOff = "turning_off";
    public string Phase = Off, OpId = "", Message = "", Since = "";
    public bool Ok = true;
    public int Pid;
    public List<string> Disabled = new List<string>(); // tasks that gaming mode itself disabled

    public static string PathOf(string dir) { return Path.Combine(dir, "state.txt"); }

    public static State Load(string dir)
    {
        string p = PathOf(dir);
        State s = Parse(SafeFile.Read(p)) ?? Parse(SafeFile.Read(p + ".bak"));
        if (s != null) return s;
        if (File.Exists(p)) throw new IOException("The state file cannot be read: " + p);
        return new State();
    }

    public static State Parse(string text)
    {
        if (text == null) return null;
        var d = new Dictionary<string, string>();
        foreach (string line in text.Split('\n'))
        {
            int i = line.IndexOf('=');
            if (i > 0) d[line.Substring(0, i)] = line.Substring(i + 1).Trim();
        }
        // "end" is written last, so a cut-off file is rejected and the backup is used.
        if (!d.ContainsKey("end") || !d.ContainsKey("phase")) return null;
        var s = new State { Phase = d["phase"] };
        if (s.Phase != Off && s.Phase != On && s.Phase != TurningOn && s.Phase != TurningOff) return null;
        string v;
        if (d.TryGetValue("op", out v)) s.OpId = v;
        if (d.TryGetValue("since", out v)) s.Since = v;
        if (d.TryGetValue("ok", out v)) s.Ok = v == "1";
        if (d.TryGetValue("pid", out v)) int.TryParse(v, out s.Pid);
        if (d.TryGetValue("message", out v)) s.Message = v.Replace(" | ", "\n");
        if (d.TryGetValue("disabled", out v)) s.Disabled = v.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).ToList();
        return s;
    }

    public string Serialize()
    {
        return "phase=" + Phase + "\r\nop=" + OpId + "\r\nsince=" + Since + "\r\nok=" + (Ok ? "1" : "0") + "\r\npid=" + Pid +
            "\r\ndisabled=" + string.Join(";", Disabled) + "\r\nmessage=" + Message.Replace("\r", "").Replace("\n", " | ") + "\r\nend=1\r\n";
    }

    public void Save(string dir) { SafeFile.Write(PathOf(dir), Serialize()); }

    public bool Busy { get { return Phase == TurningOn || Phase == TurningOff; } }
}

// ---------------------------------------------------------------- processes

class Proc
{
    public int Pid, Parent;
    public string Name = "", Path = "", Cmd = "";
    public DateTime Created;
    public override string ToString()
    {
        string c = Cmd.Length > 140 ? Cmd.Substring(0, 140) + "..." : Cmd;
        return Name + " (pid " + Pid + ")  " + (c != "" ? c : Path);
    }
}

static class Procs
{
    public static List<Proc> List()
    {
        var list = new List<Proc>();
        using (var s = new ManagementObjectSearcher("SELECT ProcessId,ParentProcessId,Name,ExecutablePath,CommandLine,CreationDate FROM Win32_Process"))
        using (var rows = s.Get())
            foreach (ManagementBaseObject o in rows)
                using (o)
                {
                    var p = new Proc
                    {
                        Pid = (int)(uint)o["ProcessId"],
                        Parent = (int)(uint)o["ParentProcessId"],
                        Name = (string)o["Name"] ?? "",
                        Path = (string)o["ExecutablePath"] ?? "",
                        Cmd = (string)o["CommandLine"] ?? "",
                    };
                    var d = o["CreationDate"] as string;
                    if (d != null) p.Created = ManagementDateTimeConverter.ToDateTime(d);
                    list.Add(p);
                }
        return list;
    }

    public static void Kill(Proc p)
    {
        try
        {
            using (var x = Process.GetProcessById(p.Pid))
            {
                if (Math.Abs((x.StartTime - p.Created).TotalSeconds) > 1) return; // the pid now belongs to another program
                x.Kill();
                Note.Write("killed " + p);
            }
        }
        catch (ArgumentException) { }         // already gone
        catch (InvalidOperationException) { } // already gone
        catch (System.ComponentModel.Win32Exception e) { Note.Write("could not kill " + p + ": " + e.Message); }
    }
}

// ---------------------------------------------------------------- scheduled tasks

static class Sched
{
    static dynamic Connect()
    {
        dynamic s = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
        s.Connect();
        return s;
    }
    static dynamic Find(string path)
    {
        if (path == "") return null;
        try { return Connect().GetFolder(@"\").GetTask(path); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }
    public static bool Exists(string path) { return Find(path) != null; }
    public static bool Enabled(string path) { dynamic t = Find(path); return t != null && (bool)t.Enabled; }
    public static void SetEnabled(string path, bool on)
    {
        dynamic t = Find(path);
        if (t == null) throw new FileNotFoundException("the task no longer exists");
        t.Enabled = on;
        if (Enabled(path) != on) throw new InvalidOperationException("Windows did not keep the change");
    }
    // The first task in the main folder whose name starts like this, or "".
    public static string Named(string start)
    {
        foreach (dynamic t in Connect().GetFolder(@"\").GetTasks(1)) if (((string)t.Name).StartsWith(start, StringComparison.OrdinalIgnoreCase)) return (string)t.Path;
        return "";
    }
    public static bool Running(string path) { dynamic t = Find(path); return t != null && ((int)t.GetInstances(0).Count > 0 || (int)t.State == 4); } // without admin rights, instances of elevated tasks are hidden
    public static void Stop(string path) { dynamic t = Find(path); if (t != null) t.Stop(0); }
    public static void Run(string path)
    {
        dynamic t = Find(path);
        if (t == null) throw new FileNotFoundException("There is no scheduled task " + path);
        t.Run(null);
    }
}
