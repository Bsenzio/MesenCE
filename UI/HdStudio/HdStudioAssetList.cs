using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Mesen.HdStudio
{
	/// <summary>
	/// Offline asset listing for command-line picking.
	///
	/// The catalog says what was captured; this listing says what the catalog entry
	/// actually shows in the live evidence. Occurrences count checkpoints where all
	/// keys of the composition are present. Frame share is the number of visible
	/// 8x8 cells matched by that asset divided by all visible cells in the frame.
	/// </summary>
	internal static class HdStudioAssetList
	{
		public static int Run(string romPath, string outFolder, bool visible, int scene, Action<string> log, bool agentList = false)
		{
			HdStudioCatalog catalog = HdStudioCatalog.Load(outFolder);
			if(catalog.Assets.Count == 0) {
				log("List: no asset catalog at " + catalog.AssetsPath + ". Run --assets after capturing the game.");
				return 1;
			}
			HdStudioLiveKeys live = HdStudioLiveKeys.Load(outFolder);
			if(live.TotalCheckpoints == 0) {
				log("List: no live evidence at " + Path.Combine(outFolder, HdStudioReport.StudioFolderName, "live") +
					". Run a live capture first; occurrences need observations, not catalog guesses.");
				return 1;
			}
			List<int> frames;
			if(scene > 0) {
				frames = live.NearestFrames(scene, 1);
				if(frames.Count == 0) {
					log("List: no live checkpoint for scene " + scene.ToString(CultureInfo.InvariantCulture) + ".");
					return 1;
				}
				log($"List: scene {scene} -> live checkpoint {frames[0]} (sampled every 30 frames).");
			} else {
				frames = live.Frames.ToList();
			}

			//Precompute per-frame counts once. With 1,300 assets and ~60 checkpoints
			//this is linear in the live evidence, not assets x cells.
			List<Dictionary<string, int>> countsPerFrame = new();
			foreach(int frame in frames) {
				countsPerFrame.Add(live.CountsByFrame.TryGetValue(frame, out Dictionary<string, int>? c)
					? c : new Dictionary<string, int>());
			}

			List<string> rows = new();
			foreach(HdStudioCatalogAsset asset in catalog.Assets) {
				if(asset.Tiles.Count == 0) {
					continue;
				}
				List<string> keys = asset.Tiles
					.Select(t => HdStudioLiveKeys.Composite(HdStudioCatalog.GetTileKey(t), t.Palette))
					.Where(k => k.Length > 1)
					.Distinct(StringComparer.OrdinalIgnoreCase)
					.ToList();
				if(keys.Count == 0) {
					continue;
				}
				int occurrences = 0;
				int visibleFrames = 0;
				double shareMax = 0;
				double shareSum = 0;
				for(int i = 0; i < frames.Count; i++) {
					Dictionary<string, int> counts = countsPerFrame[i];
					bool all = keys.All(k => counts.ContainsKey(k));
					bool any = keys.Any(k => counts.ContainsKey(k));
					if(all) {
						occurrences++;
					}
					if(any) {
						visibleFrames++;
					}
					int matched = keys.Sum(k => counts.TryGetValue(k, out int n) ? n : 0);
					int cells = live.VisibleCellsByFrame.TryGetValue(frames[i], out int v) ? v : 0;
					double share = cells > 0 ? matched / (double)cells : 0;
					shareMax = Math.Max(shareMax, share);
					shareSum += share;
				}
				if(visible && occurrences == 0) {
					continue;
				}
				double shareMean = frames.Count > 0 ? shareSum / frames.Count : 0;
				int width = asset.Width > 0 ? asset.Width : asset.Tiles.Max(t => t.X + 8);
				int height = asset.Height > 0 ? asset.Height : asset.Tiles.Max(t => t.Y + 8);
				if(agentList) {
					int shared = HdStudioCatalog.FindAssetsSharingKeys(catalog, asset.Id,
						asset.Tiles.Select(t => (HdStudioCatalog.GetTileKey(t), t.Palette))).Count;
					log($"HDS_ASSET {asset.Id}\t{asset.Kind}\t{width}\t{height}\t{occurrences}\t{shared}");
					continue;
				}
				rows.Add(string.Join("\t", new[] {
					asset.Kind,
					width.ToString(CultureInfo.InvariantCulture) + "x" + height.ToString(CultureInfo.InvariantCulture),
					asset.Tiles.Count.ToString(CultureInfo.InvariantCulture),
					keys.Count.ToString(CultureInfo.InvariantCulture),
					frames.Count.ToString(CultureInfo.InvariantCulture),
					occurrences.ToString(CultureInfo.InvariantCulture),
					visibleFrames.ToString(CultureInfo.InvariantCulture),
					shareMax.ToString("0.0000", CultureInfo.InvariantCulture),
					shareMean.ToString("0.0000", CultureInfo.InvariantCulture),
					asset.Id,
					asset.Name.Replace('\t', ' ')
				}));
			}
			rows.Sort(StringComparer.OrdinalIgnoreCase);
			log("kind\tsize\ttiles\tkeys\tcheckpoints\toccurrences\tvisibleFrames\tframeShareMax\tframeShareMean\tid\tname");
			foreach(string row in rows) {
				log(row);
			}
			log($"List: {rows.Count} asset(s) with tiles, {frames.Count} checkpoint(s)" +
				(scene > 0 ? $", scene {scene}." : "."));
			return 0;
		}
	}
}
