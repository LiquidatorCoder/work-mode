using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Threading;

// ---------------------------------------------------------------- state file

// Written by Gaming mode, a separate tool. Work mode only reads it.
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
        State s = TryRead(p) ?? TryRead(p + ".bak");
        if (s != null) return s;
        if (File.Exists(p)) throw new IOException("The state file cannot be read: " + p);
        return new State();
    }

    static State TryRead(string path)
    {
        for (int i = 0; i < 5; i++)
        {
            try
            {
                if (!File.Exists(path)) return null;
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var r = new StreamReader(fs)) return Parse(r.ReadToEnd());
            }
            catch (IOException) { Thread.Sleep(40); }
        }
        return null;
    }

    public static State Parse(string text)
    {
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
        try { return Connect().GetFolder(@"\").GetTask(path); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }
    public static void Stop(string path) { dynamic t = Find(path); if (t != null) t.Stop(0); }
    public static void Run(string path)
    {
        dynamic t = Find(path);
        if (t == null) throw new FileNotFoundException("There is no scheduled task " + path);
        t.Run(null);
    }
}
