// Doorstop entry point. Waits for the game's code to load, then hands off to SpectralMapTools.dll.
// References only mscorlib so it is safe to run before Unity is initialised.
using System;
using System.IO;
using System.Reflection;

namespace Doorstop
{
    public static class Entrypoint
    {
        static string dir;
        static bool done;

        public static void Start()
        {
            try
            {
                string self = Environment.GetEnvironmentVariable("DOORSTOP_INVOKE_DLL_PATH");
                if (string.IsNullOrEmpty(self)) self = typeof(Entrypoint).Assembly.Location;
                dir = Path.GetDirectoryName(Path.GetFullPath(self));
                try { File.WriteAllText(Path.Combine(dir, "log.txt"), DateTime.Now.ToString("HH:mm:ss.fff") + "  SMLoader started\n"); } catch { }
                AppDomain.CurrentDomain.AssemblyResolve += Resolve;
                AppDomain.CurrentDomain.AssemblyLoad += OnLoad;
            }
            catch (Exception e) { Log("Start failed: " + e); }
        }

        static Assembly Resolve(object s, ResolveEventArgs e)
        {
            try
            {
                string n = new AssemblyName(e.Name).Name;
                string p = Path.Combine(dir, n + ".dll");
                if (File.Exists(p)) return Assembly.LoadFrom(p);
            }
            catch { }
            return null;
        }

        static void OnLoad(object s, AssemblyLoadEventArgs e)
        {
            if (done) return;
            try
            {
                if (e.LoadedAssembly.GetName().Name != "Assembly-CSharp") return;
                done = true;
                Log("Assembly-CSharp loaded, starting tools");
                var a = Assembly.LoadFrom(Path.Combine(dir, "SpectralMapTools.dll"));
                a.GetType("SpectralMapTools.Bootstrap").GetMethod("Init").Invoke(null, new object[] { dir });
            }
            catch (Exception ex) { Log("Hand-off failed: " + ex); }
        }

        static void Log(string m)
        {
            try { File.AppendAllText(Path.Combine(dir ?? ".", "log.txt"), DateTime.Now.ToString("HH:mm:ss.fff") + "  " + m + "\n"); } catch { }
        }
    }
}
