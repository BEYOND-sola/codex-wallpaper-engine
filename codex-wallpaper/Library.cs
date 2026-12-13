using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32;

internal sealed class Wallpaper {
    public string Path, Title, Preview, Type;
    public override string ToString() { return Title; }
}

internal sealed class Settings {
    public List<string> Selected = new List<string>();
    public string Current;
    public bool Enabled = true, Rotate = true, StartupAnimation = true;
    public int[] WindowBounds;
    public int Opacity = 26;
}

internal sealed class Library {
    internal readonly List<Wallpaper> Items = new List<Wallpaper>();
    internal string Engine;
    internal static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 64 * 1024 * 1024 };
    static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;

    static object Get(object obj, string key) {
        var map = obj as IDictionary<string,object>;
        object value;
        return map != null && map.TryGetValue(key, out value) ? value : null;
    }
    static object Read(string path) {
        return Json.DeserializeObject(File.ReadAllText(path).TrimStart('\uFEFF', '?'));
    }
    static readonly string[] ImageExtensions={".gif",".jpg",".jpeg",".png",".bmp"};
    static string FindPreview(string dir,string declared) {
        // Workshop metadata can point to a subfolder, but never load a remote file
        // or traverse a junction outside the project to find preview artwork.
        if(!String.IsNullOrWhiteSpace(declared) && declared.IndexOf(':')<0) {
            try {
                if(!Path.IsPathRooted(declared) && ImageExtensions.Contains(Path.GetExtension(declared),Paths)) {
                    string path=dir;
                    foreach(string part in declared.Split('/','\\')) {
                        if(part=="" || part==".") continue;
                        if(part.TrimEnd() == "..") { path=null; break; }
                        path=Path.Combine(path,part);
                        if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0) { path=null; break; }
                    }
                    if(path!=null && File.Exists(path)) return path;
                }
            } catch(ArgumentException) {} catch(IOException) {} catch(UnauthorizedAccessException) {}
              catch(NotSupportedException) {}
        }
        try {
            var files=Directory.GetFiles(dir).Where(p=>ImageExtensions.Contains(Path.GetExtension(p),Paths)
                && (File.GetAttributes(p)&FileAttributes.ReparsePoint)==0).ToList();
            foreach(string name in new[]{"preview","cover","thumbnail","thumb","wallpaper","background"}) {
                string match=files.Where(p=>Paths.Equals(Path.GetFileNameWithoutExtension(p),name))
                    .OrderBy(p=>Array.IndexOf(ImageExtensions,Path.GetExtension(p).ToLowerInvariant())).FirstOrDefault();
                if(match!=null) return match;
            }
            return files.Count==1?files[0]:null;
        } catch(IOException) {} catch(UnauthorizedAccessException) {}
        return null;
    }
    public void Refresh() {
        var libraries = new HashSet<string>(Paths);
        string steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam","SteamPath",null) as string;
        if (steam != null) {
            libraries.Add(steam);
            string manifest = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            if (File.Exists(manifest))
                foreach (Match m in Regex.Matches(File.ReadAllText(manifest), @"""path""\s+""([^""]+)"""))
                    libraries.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
        }
        Engine = null;
        foreach (string name in new[]{"wallpaper64","wallpaper32"}) {
            foreach (var p in Process.GetProcessesByName(name)) {
                using (p) { try { Engine = p.MainModule.FileName; } catch (System.ComponentModel.Win32Exception) {} }
                if (Engine != null) break;
            }
            if (Engine != null) break;
        }
        if (Engine == null) throw new InvalidOperationException("请启动 Wallpaper Engine，再点击刷新壁纸库。");
        var home = new DirectoryInfo(Path.GetDirectoryName(Engine));
        libraries.Add(home.Parent.Parent.Parent.FullName);
        var roots = libraries.Select(p => Path.Combine(p,"steamapps","workshop","content","431960")).ToList();
        roots.Add(Path.Combine(home.FullName,"projects","defaultprojects"));
        roots.Add(Path.Combine(home.FullName,"projects","myprojects"));
        var found = new Dictionary<string, Wallpaper>(Paths);
        foreach (var root in roots.Where(Directory.Exists)) {
            foreach (var dir in Directory.GetDirectories(root)) {
                var project = Path.GetFullPath(Path.Combine(dir,"project.json"));
                if (!File.Exists(project)) continue;
                try {
                    var meta = Read(project);
                    string type = Get(meta,"type") as string;
                    if (type != null && !new[]{"scene","video","web"}.Contains(type, Paths)) continue;
                    string preview = FindPreview(dir,Get(meta,"preview") as string);
                    found[project] = new Wallpaper { Path = project, Type = type, Preview = preview, Title = Get(meta,"title") as string ?? Path.GetFileName(dir) };
                } catch (ArgumentException) {} catch (IOException) {} catch (InvalidOperationException) {}
            }
        }
        Items.Clear();
        Items.AddRange(found.Values.OrderBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase));
    }

    // Wallpaper Engine stores active monitor selections and saved playlists in its user configuration.
    public Dictionary<string,List<string>> Playlists() {
        var result = new Dictionary<string,List<string>>();
        var root = Read(Path.Combine(Path.GetDirectoryName(Engine),"config.json"));
        var general = Get(Get(root, Environment.UserName),"general");
        var monitors = Get(Get(general,"wallpaperconfig"),"selectedwallpapers") as IDictionary<string,object>;
        if (monitors != null) foreach (var pair in monitors) {
            var items = Get(Get(pair.Value,"playlist"),"items") as object[] ?? new[]{ Get(pair.Value,"file") };
            AddPlaylist(result, pair.Key, items);
        }
        var saved = Get(Get(general,"browser"),"playlists") as object[];
        if (saved != null) foreach(var playlist in saved) {
            var items = Get(playlist,"items") as object[];
            if (items != null) AddPlaylist(result,"已保存 · " + Get(playlist,"name"), items);
        }
        return result;
    }
    void AddPlaylist(Dictionary<string,List<string>> lists, string name, object[] entries) {
        var picks = new List<string>();
        foreach (var entry in entries) {
            var file = entry as string ?? Get(entry,"file") as string;
            if (String.IsNullOrWhiteSpace(file)) continue;
            var folder = Path.GetDirectoryName(file.Replace('/','\\'));
            var match = Items.Find(i => Paths.Equals(Path.GetDirectoryName(i.Path),folder));
            if (match != null && !picks.Contains(match.Path)) picks.Add(match.Path);
        }
        if (picks.Count > 0) lists[name] = picks;
    }
}


