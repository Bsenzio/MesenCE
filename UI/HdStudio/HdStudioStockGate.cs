using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Mesen.HdStudio
{
	/// <summary>
	/// Pixel check of a project's base (identity) pack in unmodified Mesen, using the same
	/// script and thresholds as the one-command path (Tools\alpha.py). User replacements are
	/// left out on purpose: intended art must not count as an error.
	///
	/// The project is only read. HdStudioCompiler.Compile saves the project, so it must not be
	/// used here with the replacements removed.
	/// </summary>
	internal sealed class HdStudioStockGate
	{
		public const string Passed = "pass";
		public const string Failed = "fail";
		public const string NotRun = "not-run";

		public string Status = NotRun;
		public string Reason = "";

		public string Describe() => Status switch {
			Passed => "Stock Mesen check PASSED for the base pack (replacements not included).",
			Failed => "Stock Mesen check FAILED: " + Reason,
			_ => "NOT stock-verified" + (Reason.Length > 0 ? ": " + Reason : ".")
		};

		private static string VerdictPath(HdStudioProject project) => Path.Combine(project.ProjectFolder, "verify", "gate.json");

		/// <summary>Identifies the base pack a verdict belongs to, so a rediscovery invalidates it.</summary>
		private static string BaseFingerprint(HdStudioProject project)
		{
			string text = project.RomSha1 + "\n" + string.Join("\n", HdStudioCompiler.ReadBaseLines(project));
			return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
		}

		public static HdStudioStockGate Load(HdStudioProject project)
		{
			HdStudioStockGate gate = new();
			try {
				string path = VerdictPath(project);
				if(!File.Exists(path)) {
					return gate;
				}
				using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
				if(doc.RootElement.GetProperty("base").GetString() == BaseFingerprint(project)) {
					gate.Status = doc.RootElement.GetProperty("status").GetString() ?? NotRun;
					gate.Reason = doc.RootElement.GetProperty("reason").GetString() ?? "";
				}
			} catch {
				//An unreadable verdict is the same as no verdict.
			}
			return gate;
		}

		public static HdStudioStockGate Run(HdStudioProject project, Action<string>? log = null)
		{
			HdStudioStockGate gate = new();
			string work = Path.Combine(Path.GetTempPath(), "hdstudio-gate-" + Guid.NewGuid().ToString("N").Substring(0, 8));
			try {
				string appFolder = Path.GetDirectoryName(Program.ExePath) ?? "";
				string script = Path.Combine(appFolder, "Tools", "alpha.py");
				if(!File.Exists(script) || !File.Exists(Path.Combine(appFolder, "StockMesen", "Mesen.exe"))) {
					gate.Reason = "this build has no Tools\\alpha.py or StockMesen\\Mesen.exe.";
					return Save(project, gate);
				}

				string pack = Path.Combine(work, "base-pack");
				Directory.CreateDirectory(pack);
				List<string> lines = HdStudioCompiler.ReadBaseLines(project);
				if(!lines.Any(l => l.Contains("<tile>", StringComparison.Ordinal))) {
					gate.Status = Failed;
					gate.Reason = "the base pack has no tiles.";
					return Save(project, gate);
				}
				File.WriteAllLines(Path.Combine(pack, "hires.txt"), lines, new UTF8Encoding(false));
				foreach(string line in lines.Where(l => l.StartsWith("<img>", StringComparison.Ordinal))) {
					string name = line.Substring(5).Trim();
					string source = Path.Combine(project.PackFolder, name);
					if(File.Exists(source)) {
						File.Copy(source, Path.Combine(pack, name), true);
					}
				}

				string output = Path.Combine(work, "out");
				ProcessStartInfo info = new("python") {
					UseShellExecute = false,
					RedirectStandardOutput = true,
					RedirectStandardError = true,
					CreateNoWindow = true
				};
				foreach(string arg in new[] { "-I", script, project.RomPath, "--pack", pack, "--out", output }) {
					info.ArgumentList.Add(arg);
				}
				StringBuilder console = new();
				using Process process = new() { StartInfo = info };
				process.OutputDataReceived += (s, e) => { if(e.Data != null) { lock(console) { console.AppendLine(e.Data); } log?.Invoke(e.Data); } };
				process.ErrorDataReceived += (s, e) => { if(e.Data != null) { lock(console) { console.AppendLine(e.Data); } log?.Invoke(e.Data); } };
				process.Start();
				process.BeginOutputReadLine();
				process.BeginErrorReadLine();
				if(!process.WaitForExit(1500000)) {
					process.Kill(true);
					gate.Reason = "the stock check timed out.";
					return Save(project, gate);
				}
				process.WaitForExit();

				string statusFolder = Path.Combine(output, "status");
				string? statusFile = Directory.Exists(statusFolder) ? Directory.GetFiles(statusFolder, "*.json").FirstOrDefault() : null;
				if(statusFile == null) {
					gate.Reason = "the stock check did not finish: " + console.ToString().Trim().Split('\n').LastOrDefault();
					return Save(project, gate);
				}
				using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(statusFile));
				JsonElement root = doc.RootElement;
				gate.Status = root.GetProperty("status").GetString() == "ok" ? Passed : Failed;
				gate.Reason = root.TryGetProperty("reason", out JsonElement reason) ? reason.GetString() ?? "" : "";
			} catch(System.ComponentModel.Win32Exception) {
				gate.Reason = "Python (with Pillow and numpy) was not found on PATH.";
			} catch(Exception ex) {
				gate.Reason = ex.Message;
			} finally {
				try { if(Directory.Exists(work)) Directory.Delete(work, true); } catch { }
			}
			return Save(project, gate);
		}

		private static HdStudioStockGate Save(HdStudioProject project, HdStudioStockGate gate)
		{
			try {
				string path = VerdictPath(project);
				Directory.CreateDirectory(Path.GetDirectoryName(path)!);
				using FileStream stream = File.Create(path);
				using Utf8JsonWriter json = new(stream);
				json.WriteStartObject();
				json.WriteString("status", gate.Status);
				json.WriteString("reason", gate.Reason);
				json.WriteString("base", BaseFingerprint(project));
				json.WriteEndObject();
			} catch {
				//The verdict is still shown to the user even if it cannot be stored.
			}
			return gate;
		}
	}
}
