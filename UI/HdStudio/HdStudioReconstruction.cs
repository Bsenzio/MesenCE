using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace Mesen.HdStudio
{
    internal static class HdStudioReconstruction
    {
        public static Process Start(string rom, string pack, IEnumerable<string>? options = null)
        {
            string script = Path.Combine(AppContext.BaseDirectory, "Tools", "reconstruction.py");
            if(!File.Exists(script)) throw new FileNotFoundException("The reconstruction workshop is missing", script);
            var info = new ProcessStartInfo("python") { UseShellExecute = false, CreateNoWindow = true };
            foreach(string arg in new[] { script, Path.GetFullPath(pack), "--rom", Path.GetFullPath(rom), "--engine", Path.Combine(AppContext.BaseDirectory, "Mesen.exe") }) {
                info.ArgumentList.Add(arg);
            }
            if(options != null) foreach(string arg in options) info.ArgumentList.Add(arg);
            return Process.Start(info) ?? throw new InvalidOperationException("The reconstruction workshop could not be started.");
        }
    }
}
