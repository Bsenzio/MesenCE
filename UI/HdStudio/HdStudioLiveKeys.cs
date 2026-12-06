using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Mesen.HdStudio
{
	/// <summary>
	/// Live key evidence from HdStudio/live/*.tsv.
	///
	/// A CHR-RAM tile is identified by its runtime tile bytes, not by a cartridge
	/// index. Games rewrite CHR-RAM constantly, so one observed value is not a
	/// stable key for the whole run. This index keeps every observed value per
	/// checkpoint and per CHR address. The importer uses it to (a) expand an asset
	/// to all uploads seen at the same address and (b) warn when an asset has no
	/// live key at all instead of writing an entry that can never match.
	/// </summary>
	internal sealed class HdStudioLiveKeys
	{
		public readonly SortedSet<int> Frames = new();
		public readonly Dictionary<int, Dictionary<string, int>> CountsByFrame = new();
		public readonly Dictionary<int, int> VisibleCellsByFrame = new();
		/// <summary>CHR address -> observed tileData|palette values (CHR-RAM only).</summary>
		public readonly Dictionary<int, HashSet<string>> AddrData = new();
		/// <summary>tileData|palette -> CHR addresses where that value was observed.</summary>
		public readonly Dictionary<string, HashSet<int>> KeyAddr = new();

		public int TotalCheckpoints => Frames.Count;

		public static HdStudioLiveKeys Load(string packFolder)
		{
			HdStudioLiveKeys index = new();
			string live = Path.Combine(packFolder, HdStudioReport.StudioFolderName, "live");
			if(!Directory.Exists(live)) {
				return index;
			}
			//live-frames.tsv lists every checkpoint, including frames whose screen
			//contained no sprite/background cell (those count as zero observations).
			string framePath = Path.Combine(live, "live-frames.tsv");
			if(File.Exists(framePath)) {
				foreach(string line in File.ReadLines(framePath)) {
					if(line.Length == 0 || line[0] == '#') {
						continue;
					}
					string[] p = line.Split('\t');
					if(p.Length > 0 && int.TryParse(p[0], out int frame)) {
						index.Frames.Add(frame);
					}
				}
			}
			ReadSprites(Path.Combine(live, "live-sprites.tsv"), index);
			ReadBackgrounds(Path.Combine(live, "live-background-frames.tsv"), index);
			ReadPatterns(Path.Combine(live, "live-patterns.tsv"), index);
			if(index.Frames.Count == 0) {
				foreach(int frame in index.CountsByFrame.Keys.OrderBy(v => v)) {
					index.Frames.Add(frame);
				}
			}
			return index;
		}

		public static string Composite(string key, string palette)
		{
			return (key ?? "").ToUpperInvariant() + "|" + (palette ?? "").ToUpperInvariant();
		}

		private static void AddCell(HdStudioLiveKeys index, int frame, int chrAddr, string key,
			string palette, string chrType, bool chrRam)
		{
			key = (key ?? "").ToUpperInvariant();
			palette = (palette ?? "").ToUpperInvariant();
			if(key.Length == 0 || palette.Length != 8) {
				return;
			}
			index.Frames.Add(frame);
			if(!index.CountsByFrame.TryGetValue(frame, out Dictionary<string, int>? counts)) {
				index.CountsByFrame[frame] = counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
			}
			string composite = Composite(key, palette);
			counts[composite] = counts.TryGetValue(composite, out int n) ? n + 1 : 1;
			index.VisibleCellsByFrame[frame] = index.VisibleCellsByFrame.TryGetValue(frame, out int cells) ? cells + 1 : 1;
			if(chrRam && key.Length == 32 && chrAddr >= 0) {
				if(!index.AddrData.TryGetValue(chrAddr, out HashSet<string>? data)) {
					index.AddrData[chrAddr] = data = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
				}
				data.Add(composite);
				if(!index.KeyAddr.TryGetValue(composite, out HashSet<int>? addrs)) {
					index.KeyAddr[composite] = addrs = new HashSet<int>();
				}
				addrs.Add(chrAddr);
			}
		}

		private static void ReadSprites(string path, HdStudioLiveKeys index)
		{
			if(!File.Exists(path)) {
				return;
			}
			string[]? header = null;
			foreach(string line in File.ReadLines(path)) {
				if(line.Length == 0) {
					continue;
				}
				if(line[0] == '#') {
					header = line.Substring(1).Split('\t');
					continue;
				}
				if(header == null) {
					continue;
				}
				string[] p = line.Split('\t');
				if(p.Length != header.Length) {
					continue;
				}
				Dictionary<string, string> row = Row(header, p);
				if(!int.TryParse(Get(row, "frame"), out int frame)) {
					continue;
				}
				string chrType = Get(row, "chrType");
				string key = Get(row, "pattern");
				bool ram = chrType.Contains("Ram", StringComparison.OrdinalIgnoreCase);
				int chrAddr = ParseInt(Get(row, "chrAddr"), -1);
				AddCell(index, frame, chrAddr, key, Get(row, "palette"), chrType, ram);
			}
		}

		private static void ReadBackgrounds(string path, HdStudioLiveKeys index)
		{
			if(!File.Exists(path)) {
				return;
			}
			string[]? header = null;
			foreach(string line in File.ReadLines(path)) {
				if(line.Length == 0) {
					continue;
				}
				if(line[0] == '#') {
					header = line.Substring(1).Split('\t');
					continue;
				}
				if(header == null) {
					continue;
				}
				string[] p = line.Split('\t');
				if(p.Length != header.Length) {
					continue;
				}
				Dictionary<string, string> row = Row(header, p);
				if(!int.TryParse(Get(row, "frame"), out int frame)) {
					continue;
				}
				string chrType = Get(row, "chrType");
				bool ram = chrType.Contains("Ram", StringComparison.OrdinalIgnoreCase);
				string key = ram ? Get(row, "data") : Get(row, "pattern");
				if(key.Length == 0) {
					key = Get(row, "data");
				}
				int chrAddr = ParseInt(Get(row, "chrAddr"), -1);
				AddCell(index, frame, chrAddr, key, Get(row, "palette"), chrType, ram);
			}
		}

		private static void ReadPatterns(string path, HdStudioLiveKeys index)
		{
			if(!File.Exists(path)) {
				return;
			}
			string[]? header = null;
			foreach(string line in File.ReadLines(path)) {
				if(line.Length == 0) {
					continue;
				}
				if(line[0] == '#') {
					header = line.Substring(1).Split('\t');
					continue;
				}
				if(header == null) {
					continue;
				}
				string[] p = line.Split('\t');
				if(p.Length != header.Length) {
					continue;
				}
				Dictionary<string, string> row = Row(header, p);
				string key = Get(row, "key");
				string data = Get(row, "tileData");
				string chrType = Get(row, "chrType");
				int chrAddr = ParseInt(Get(row, "chrAddress"), -1);
				if(chrAddr < 0) {
					chrAddr = ParseInt(Get(row, "chrAddr"), -1);
				}
				if(chrAddr >= 0 && data.Length == 32) {
					if(!index.AddrData.TryGetValue(chrAddr, out HashSet<string>? values)) {
						index.AddrData[chrAddr] = values = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
					}
					//A pattern record has no palette. Keep the address map for the
					//value itself; palette-specific entries come from frame cells.
					values.Add(data.ToUpperInvariant() + "|*");
				}
			}
		}

		private static string Get(Dictionary<string, string> row, string name)
		{
			return row.TryGetValue(name, out string? value) ? value : "";
		}

		private static Dictionary<string, string> Row(string[] header, string[] parts)
		{
			Dictionary<string, string> row = new(StringComparer.OrdinalIgnoreCase);
			for(int i = 0; i < header.Length && i < parts.Length; i++) {
				row[header[i]] = parts[i];
			}
			return row;
		}

		private static int ParseInt(string value, int fallback)
		{
			return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int result) ? result : fallback;
		}

		/// <summary>CHR-RAM values observed at an address (or at the addresses where the
		/// original key was seen), restricted to the same palette.</summary>
		public List<string> AlternateKeys(string key, string palette, int chrAddr, int limit = 128)
		{
			key = (key ?? "").ToUpperInvariant();
			palette = (palette ?? "").ToUpperInvariant();
			string composite = Composite(key, palette);
			HashSet<string> result = new(StringComparer.OrdinalIgnoreCase) { composite };
			IEnumerable<int> addresses;
			if(chrAddr >= 0) {
				addresses = new[] { chrAddr };
			} else if(KeyAddr.TryGetValue(composite, out HashSet<int>? known)) {
				addresses = known;
			} else {
				addresses = Array.Empty<int>();
			}
			foreach(int address in addresses) {
				if(!AddrData.TryGetValue(address, out HashSet<string>? values)) {
					continue;
				}
				foreach(string value in values) {
					if(value.EndsWith("|*", StringComparison.Ordinal)) {
						string data = value.Substring(0, value.Length - 2);
						result.Add(Composite(data, palette));
					} else if(value.EndsWith("|" + palette, StringComparison.OrdinalIgnoreCase)) {
						result.Add(value);
					}
				}
			}
			return result.OrderBy(v => v, StringComparer.Ordinal).Take(limit).ToList();
		}

		/// <summary>Checkpoints where every key of the asset is present (composition
		/// visible) and where at least one key is present (any fragment visible).</summary>
		public (int All, int Any) CheckpointsContaining(IEnumerable<(string Key, string Palette)> keys)
		{
			List<string> wanted = keys.Select(k => Composite(k.Key, k.Palette))
				.Where(k => k.Length > 1)
				.Distinct(StringComparer.OrdinalIgnoreCase)
				.ToList();
			if(wanted.Count == 0) {
				return (0, 0);
			}
			int all = 0;
			int any = 0;
			foreach(int frame in Frames) {
				Dictionary<string, int> counts = CountsByFrame.TryGetValue(frame, out Dictionary<string, int>? c)
					? c : new Dictionary<string, int>();
				int present = wanted.Count(k => counts.ContainsKey(k));
				if(present == wanted.Count) {
					all++;
				}
				if(present > 0) {
					any++;
				}
			}
			return (all, any);
		}

		/// <summary>Checkpoints where every composition position has at least one of
		/// its observed keys. Expanded CHR-RAM tiles have several alternative keys at
		/// one position; requiring all of them would make a real composition count as
		/// never complete.</summary>
		public (int All, int Any) CheckpointsForComposition(
			IEnumerable<IEnumerable<(string Key, string Palette)>> positions)
		{
			List<List<string>> wanted = new();
			foreach(IEnumerable<(string Key, string Palette)> position in positions) {
				List<string> keys = position.Select(k => Composite(k.Key, k.Palette))
					.Where(k => k.Length > 1)
					.Distinct(StringComparer.OrdinalIgnoreCase)
					.ToList();
				if(keys.Count > 0) {
					wanted.Add(keys);
				}
			}
			if(wanted.Count == 0) {
				return (0, 0);
			}
			int all = 0;
			int any = 0;
			foreach(int frame in Frames) {
				Dictionary<string, int> counts = CountsByFrame.TryGetValue(frame, out Dictionary<string, int>? c)
					? c : new Dictionary<string, int>();
				int present = wanted.Count(keys => keys.Any(k => counts.ContainsKey(k)));
				if(present == wanted.Count) {
					all++;
				}
				if(present > 0) {
					any++;
				}
			}
			return (all, any);
		}

		public List<int> NearestFrames(int scene, int count = 1)
		{
			if(Frames.Count == 0) {
				return new List<int>();
			}
			return Frames.OrderBy(f => Math.Abs(f - scene)).ThenBy(f => f).Take(count).ToList();
		}

		/// <summary>Returns the tile specs plus every CHR-RAM upload observed at the
		/// same address, so a compiled pack keeps matching after the game rewrites
		/// the slot.</summary>
		public List<HdStudioArtwork.TileSpec> ExpandChrRamTiles(
			IReadOnlyList<HdStudioArtwork.TileSpec> specs, out int added)
		{
			added = 0;
			List<HdStudioArtwork.TileSpec> result = new(specs.Count);
			foreach(HdStudioArtwork.TileSpec spec in specs) {
				result.Add(spec);
				if(spec.TileData == null || spec.TileData.Length != 32 ||
					!spec.ChrType.Contains("ChrRam", StringComparison.OrdinalIgnoreCase)) {
					continue;
				}
				foreach(string alt in AlternateKeys(spec.TileData, spec.Palette, spec.ChrAddr)) {
					string altData = alt.Split('|')[0];
					if(string.Equals(altData, spec.TileData, StringComparison.OrdinalIgnoreCase)) {
						continue;
					}
					result.Add(new HdStudioArtwork.TileSpec() {
						Pattern = altData,
						TileData = altData,
						ChrType = spec.ChrType,
						ChrAddr = spec.ChrAddr,
						X = spec.X,
						Y = spec.Y,
						FlipH = spec.FlipH,
						FlipV = spec.FlipV,
						BackgroundPriority = spec.BackgroundPriority,
						Palette = spec.Palette,
						Condition = spec.Condition
					});
					added++;
				}
			}
			return result;
		}
	}
}
