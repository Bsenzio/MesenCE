using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using SkiaSharp;

namespace Mesen.HdStudio
{
	/// <summary>
	/// HD Studio: generalized user-art importer.
	///
	/// The user selects an asset from HdStudio/assets/assets.json and supplies any supported
	/// image. The whole composed object is processed once (background removal, crop, aspect
	/// ratio, anchor alignment), then segmented into the object's original 8x8 tile grid.
	/// Individual NES tiles are never resized independently.
	///
	/// The output is a standard Mesen HD pack: a new sheet plus exact tile entries. Mirrored
	/// occurrences are stored unflipped because Mesen flips the replacement at render time.
	/// The same import is recorded in the editable HdStudio project when one can be created.
	/// </summary>
	internal static class HdStudioImporter
	{
		internal class Options
		{
			public string AssetId = "";
			public string ImagePath = "";
			public string ImportName = "";
			public bool RemoveBackground;
			public int BackgroundTolerance = 40;
			public bool KeepLargestComponent;
			public bool Crop = true;
			public string Fit = "contain";
			public string Anchor = "center";
			public int Padding;
			public int PackScale;
			public bool MirrorConditions;
			public bool MatchBackgroundPriority;
			public bool AllPaletteVariants;
			public string ExtraCondition = "";
			public string ConditionMapPath = "";
			public bool Minimal;
			public bool DryRun;
			/// <summary>Accept keys shared with other captured assets instead of
			/// refusing the import. The compiler records the shared replacement.</summary>
			public bool MergeShared;
			/// <summary>Write an asset whose keys were never observed in the live
			/// evidence. Off by default so a stale catalog entry cannot be a silent
			/// no-op.</summary>
			public bool AllowStale;
		}

		public static int Run(string romPath, string outFolder, Options options, uint[] nesPalette, Action<string> log)
		{
			if(string.IsNullOrWhiteSpace(options.AssetId) || string.IsNullOrWhiteSpace(options.ImagePath)) {
				log("Import: --asset=ID and --image=FILE are required.");
				return 1;
			}

			HdStudioCatalog catalog = HdStudioCatalog.Load(outFolder);
			string assetsPath = catalog.AssetsPath;
			if(!File.Exists(assetsPath)) {
				log("Import: no asset schema at " + assetsPath + ". Run --assets after capturing the game.");
				return 1;
			}
			if(!File.Exists(options.ImagePath)) {
				log("Import: image not found: " + options.ImagePath);
				return 1;
			}
			if(!File.Exists(Path.Combine(outFolder, "hires.txt"))) {
				options.Minimal = true;
			}

			HdStudioCatalogAsset? asset = catalog.Find(options.AssetId);
			if(asset == null) {
				log("Import: no asset matches '" + options.AssetId + "'.");
				return 1;
			}
			if(asset.Tiles.Count == 0) {
				log("Import: the selected asset has no tile occurrences; capture it with the mapper-aware atlas first.");
				return 1;
			}

			//Live evidence is the only source that can tell whether a CHR-RAM key is
			//still on screen. Without it the importer must not pretend a stale key is
			//usable: standard Mesen would silently change zero pixels.
			HdStudioLiveKeys liveKeys = HdStudioLiveKeys.Load(outFolder);
			List<(string Key, string Palette)> originalKeys = asset.Tiles
				.Select(t => (HdStudioCatalog.GetTileKey(t), t.Palette))
				.Where(k => k.Item1.Length > 0)
				.Distinct()
				.ToList();
			List<List<(string Key, string Palette)>> positionKeys = asset.Tiles
				.GroupBy(t => (t.X, t.Y))
				.Select(g => g.Select(t => (HdStudioCatalog.GetTileKey(t), t.Palette))
					.Where(k => k.Item1.Length > 0).ToList())
				.Where(g => g.Count > 0)
				.ToList();
			int checkpoints = liveKeys.TotalCheckpoints;
			(int allSeen, int anySeen) = liveKeys.CheckpointsForComposition(positionKeys);
			if(checkpoints > 0) {
				if(anySeen == 0 && !options.AllowStale) {
					string sample = string.Join(", ", originalKeys.Take(4).Select(k =>
						k.Key.Substring(0, Math.Min(12, k.Key.Length)) + "/" + k.Palette));
					log($"Import: error: unstable-key (seen in 0 of {checkpoints} checkpoints): " +
						$"none of this asset's {originalKeys.Count} key(s) ({sample}) was observed in the live capture. " +
						"A standard Mesen pack would match nothing. Re-run the Obtain capture, choose another asset, " +
						"or pass --allow-stale to write it anyway.");
					return 1;
				}
				if(allSeen < checkpoints) {
					log($"Import: warning: unstable-key (seen in {anySeen} of {checkpoints} checkpoints; full composition in {allSeen}). " +
						"CHR-RAM keys are expanded over every upload observed at the same address so later scenes still match.");
				}
			} else {
				log("Import: warning: no live evidence (HdStudio/live) in this pack; the stale-key check was skipped.");
			}

			NesRomData rom = NesRomData.Load(romPath);
			int packScale = ReadPackScale(outFolder, options.Minimal);
			if(options.PackScale > 0) {
				if(!options.Minimal && options.PackScale != packScale) {
					log($"Import: the existing pack is {packScale}x; a different scale requires --minimal. Refusing to write {options.PackScale}x tiles into it.");
					return 1;
				}
				packScale = options.PackScale;
			}
			int width = asset.Width > 0 ? asset.Width : asset.Tiles.Max(t => t.X + 8);
			int height = asset.Height > 0 ? asset.Height : asset.Tiles.Max(t => t.Y + 8);
			int targetWidth = width * packScale;
			int targetHeight = height * packScale;

			HdStudioAdaptationSettings settings = new() {
				RemoveBackground = options.RemoveBackground,
				BackgroundTolerance = options.BackgroundTolerance,
				KeepLargestComponent = options.KeepLargestComponent,
				Crop = options.Crop,
				Fit = options.Fit,
				Anchor = options.Anchor,
				Padding = options.Padding,
				MirrorConditions = options.MirrorConditions,
				MatchBackgroundPriority = options.MatchBackgroundPriority,
				AllPaletteVariants = options.AllPaletteVariants,
				ExtraCondition = options.ExtraCondition
			};
			LoadConditionMap(options.ConditionMapPath, settings, log);

			HdStudioArtwork.ArtworkImage source = HdStudioArtwork.LoadImage(options.ImagePath);
			if(settings.RemoveBackground) {
				HdStudioArtwork.RemoveBackground(source, settings.BackgroundTolerance);
			}
			if(settings.KeepLargestComponent) {
				HdStudioArtwork.KeepLargestComponent(source);
			}
			SKRectI bounds = settings.Crop ? HdStudioArtwork.AlphaBounds(source) : new SKRectI(0, 0, source.Width, source.Height);
			if(bounds.Width <= 0 || bounds.Height <= 0) {
				log("Import: the image is empty or fully transparent.");
				return 1;
			}

			SKColor[] composed = HdStudioArtwork.Compose(source, bounds, targetWidth, targetHeight, settings);
			string slug = HdStudioArtwork.SafeSlug(string.IsNullOrWhiteSpace(options.ImportName) ? asset.Name : options.ImportName) + "_" + asset.Id.Split(':').Last();
			string importsFolder = Path.Combine(outFolder, HdStudioReport.StudioFolderName, "imports");
			Directory.CreateDirectory(importsFolder);

			List<HdStudioArtwork.TileSpec> tileSpecs = asset.Tiles.Select(t => new HdStudioArtwork.TileSpec() {
				Pattern = t.Pattern,
				TileData = t.TileData,
				ChrType = t.ChrType,
				ChrAddr = t.ChrAddress,
				X = t.X,
				Y = t.Y,
				FlipH = t.FlipH,
				FlipV = t.FlipV,
				BackgroundPriority = t.BackgroundPriority,
				Palette = t.Palette,
				Condition = HdStudioArtwork.LookupCellCondition(settings.CellConditions, t.Pattern, t.X, t.Y) is { Length: > 0 } mapped ? mapped : settings.ExtraCondition
			}).ToList();

			//CHR-RAM identity is the tile bytes currently loaded at an address. The
			//catalog records the bytes at one observation; the game rewrites them every
			//level/frame. Emit every value observed at the same address so the key set
			//is stable for the whole capture, not just the frame that was picked.
			List<HdStudioArtwork.TileSpec> expanded = liveKeys.ExpandChrRamTiles(tileSpecs, out int expansionCount);
			if(expansionCount > 0) {
				log($"Import: stable keys: {asset.Tiles.Count} tile(s) expanded over {expansionCount} additional observed CHR-RAM upload(s) at the same address.");
			}

			uint[] original = HdStudioArtwork.RenderOriginal(tileSpecs, rom, nesPalette, Math.Max(8, asset.Width), Math.Max(8, asset.Height));
			uint[] replacementPixels = composed.Select(HdStudioArtwork.ToArgb).ToArray();
			HdStudioArtwork.WritePreviews(importsFolder, slug, original, Math.Max(8, asset.Width), Math.Max(8, asset.Height), replacementPixels, targetWidth, targetHeight, log);

			//Segment the one composed image into replacement tiles.
			List<HdStudioArtwork.Cell> cells = HdStudioArtwork.BuildCells(expanded, composed, targetWidth, targetHeight, packScale, settings.MirrorConditions, log, settings.AllPaletteVariants ? asset.PaletteVariants : null, settings.MatchBackgroundPriority, settings.ExtraCondition);
			if(cells.Count == 0) {
				log("Import: no replacement cells were produced.");
				return 1;
			}
			List<HdStudioCatalogAsset> sharedAssets = HdStudioCatalog.FindAssetsSharingKeys(catalog, asset.Id,
				cells.Select(c => (c.Key, c.Palette)));
			if(sharedAssets.Count > 0) {
				string names = string.Join(", ", sharedAssets.Take(6).Select(a => a.Name));
				if(sharedAssets.Count > 6) {
					names += ", ...";
				}
				List<string> sharedKeys = new();
				foreach(HdStudioCatalogAsset other in sharedAssets) {
					foreach(HdStudioCatalogTile tile in other.Tiles) {
						string key = HdStudioCatalog.GetTileKey(tile);
						string composite = key.ToUpperInvariant() + "|" + (tile.Palette ?? "").ToUpperInvariant();
						if(cells.Any(c => string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase) &&
							string.Equals(c.Palette, tile.Palette, StringComparison.OrdinalIgnoreCase)) &&
							!sharedKeys.Contains(composite, StringComparer.OrdinalIgnoreCase)) {
							sharedKeys.Add(composite);
						}
						if(sharedKeys.Count >= 6) {
							break;
						}
					}
					if(sharedKeys.Count >= 6) {
						break;
					}
				}
				string keyList = sharedKeys.Count > 0 ? (" Shared key(s): " + string.Join(", ", sharedKeys)) : "";
				if(!options.MergeShared) {
					log($"Import: error: shared-key conflict: {cells.Count} cell(s) use tile+palette keys also used by " +
						$"{sharedAssets.Count} other captured asset(s): {names}.{keyList} Standard Mesen cannot distinguish " +
						"them without a condition. Pass --merge-shared to replace all of them together, add " +
						"--condition/--condition-map, or choose a disjoint asset.");
					return 1;
				}
				log($"Import: warning: merging shared keys with {sharedAssets.Count} other captured asset(s): {names}.{keyList} " +
					"--merge-shared requested; all occurrences will be replaced together.");
			}

			int tileSize = 8 * packScale;
			bool managed = !options.DryRun && !options.Minimal;
			string sheetName = $"HdStudioImport_{slug}.png";
			if(!managed) {
				string sheetPath = Path.Combine(outFolder, sheetName);
				uint[] sheet = new uint[cells.Count * tileSize * tileSize];
				for(int i = 0; i < cells.Count; i++) {
					HdStudioArtwork.Blit(sheet, cells.Count * tileSize, tileSize, cells[i].X, 0, cells[i].Pixels, tileSize);
				}
				HdStudioPng.Write(sheetPath, sheet, cells.Count * tileSize, tileSize);
			}

			string hiresPath = Path.Combine(outFolder, "hires.txt");
			if(!options.DryRun && !managed) {
				string conditionSource = string.Join("&", new[] { settings.ExtraCondition }.Concat(settings.CellConditions.Values));
				WriteHires(hiresPath, sheetName, cells, packScale, rom, options.Minimal, conditionSource, log);
			}

			string manifestPath = WriteManifest(importsFolder, slug, options, asset, cells, sheetName, width, height, targetWidth, targetHeight, packScale);
			log($"Import: {asset.Name} ({asset.Kind}) -> {cells.Count} replacement tiles, pack scale {packScale}x{(options.DryRun ? " (dry run)" : "")}.");

			if(!options.DryRun) {
				HdStudioProject? project = RecordInProject(romPath, outFolder, options, asset, cells, sharedAssets, sheetName, manifestPath, width, height, targetWidth, targetHeight, packScale, settings, managed, log);
				if(managed) {
					if(project == null) {
						log("Import: the project could not be created, so the pack was not modified.");
						return 1;
					}
					HdStudioCompileResult result = HdStudioCompiler.Compile(project, log);
					if(!result.Success) {
						log("Import: the standard pack build failed.");
						return 1;
					}
				}
			}
			return 0;
		}

		private static HdStudioProject? RecordInProject(string romPath, string outFolder, Options options, HdStudioCatalogAsset asset, List<HdStudioArtwork.Cell> cells, List<HdStudioCatalogAsset> sharedAssets, string sheetName, string manifestPath, int width, int height, int targetWidth, int targetHeight, int packScale, HdStudioAdaptationSettings settings, bool managed, Action<string> log)
		{
			try {
				string projectPath = HdStudioProject.GetDefaultPath(outFolder);
				HdStudioProject project = File.Exists(projectPath) ? HdStudioProject.Load(projectPath) : HdStudioProject.Create(romPath, outFolder, packScale, log);
				if(project.OutputScale != packScale) {
					log($"Import: outputScale follows the import scale: project {project.OutputScale}x -> {packScale}x.");
					project.OutputScale = packScale;
				}
				string id = "replacement:" + HdStudioProject.StableId(asset.Id + "|" + (managed ? "managed" : "legacy"));
				HdStudioReplacement? replacement = project.Replacements.FirstOrDefault(r => string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase));
				if(replacement == null) {
					replacement = new HdStudioReplacement() {
						Id = id,
						AssetId = asset.Id,
						AssetName = asset.Name,
						AssetKind = asset.Kind,
						CreatedAtUtc = DateTime.UtcNow.ToString("O")
					};
					project.Replacements.Add(replacement);
				}
				replacement.Sheet = sheetName;
				replacement.SourceImage = project.StoreArtwork(options.ImagePath, id);
				replacement.PackScale = packScale;
				replacement.OriginalWidth = width;
				replacement.OriginalHeight = height;
				replacement.TargetWidth = targetWidth;
				replacement.TargetHeight = targetHeight;
				replacement.Approval = "approved";
				replacement.AllowSharedReplacement = options.MergeShared && sharedAssets.Count > 0;
				replacement.UpdatedAtUtc = DateTime.UtcNow.ToString("O");
				//A managed import is emitted by the compiler, so it is not part of the immutable
				//base snapshot. A legacy/minimal import was written straight into hires.txt and
				//is kept in the base instead.
				replacement.LegacyManifest = managed ? "" : Path.GetFileName(manifestPath);
				replacement.Settings.RemoveBackground = settings.RemoveBackground;
				replacement.Settings.BackgroundTolerance = settings.BackgroundTolerance;
				replacement.Settings.KeepLargestComponent = settings.KeepLargestComponent;
				replacement.Settings.Crop = settings.Crop;
				replacement.Settings.Fit = settings.Fit;
				replacement.Settings.Anchor = settings.Anchor;
				replacement.Settings.Padding = settings.Padding;
				replacement.Settings.MirrorConditions = settings.MirrorConditions;
				replacement.Settings.MatchBackgroundPriority = settings.MatchBackgroundPriority;
				replacement.Settings.AllPaletteVariants = settings.AllPaletteVariants;
				replacement.Settings.ExtraCondition = settings.ExtraCondition;
				replacement.Settings.ContextRule = settings.ContextRule;
				replacement.Settings.ContextStatus = settings.ContextStatus;
				replacement.Settings.CellConditions.Clear();
				foreach(KeyValuePair<string, string> pair in settings.CellConditions) {
					replacement.Settings.CellConditions[pair.Key] = pair.Value;
				}
				replacement.Warnings.Clear();
				if(sharedAssets.Count > 0) {
					string names = string.Join(", ", sharedAssets.Take(6).Select(a => a.Name));
					if(sharedAssets.Count > 6) {
						names += ", ...";
					}
					replacement.Warnings.Add($"Shared tile+palette keys with {sharedAssets.Count} other asset(s): {names}. They are replaced together unless a supported condition distinguishes them.");
				}
				replacement.Cells.Clear();
				foreach(HdStudioArtwork.Cell cell in cells) {
					replacement.Cells.Add(new HdStudioReplacementCell() {
						Key = cell.Key,
						Palette = cell.Palette,
						Condition = cell.Condition,
						SheetX = cell.X
					});
				}
				project.Save(projectPath);
				log("Import: recorded in project " + projectPath);
				return project;
			} catch(Exception ex) {
				log("Import: warning: the project file could not be updated: " + ex.Message);
				return null;
			}
		}

		/// <summary>
		/// Loads an automatic context-rule plan. The plan maps each observed pattern key to
		/// a parser-supported standard Mesen condition expression. Keys are matched by the
		/// same uppercase pattern/CHR-RAM identity used by the compiler.
		/// </summary>
		private static void LoadConditionMap(string path, HdStudioAdaptationSettings settings, Action<string> log)
		{
			if(string.IsNullOrWhiteSpace(path)) {
				return;
			}
			try {
				using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
				JsonElement root = doc.RootElement;
				if(root.TryGetProperty("contextRule", out JsonElement rule) && rule.ValueKind == JsonValueKind.String) {
					settings.ContextRule = rule.GetString() ?? "";
				}
				if(root.TryGetProperty("status", out JsonElement status) && status.ValueKind == JsonValueKind.String) {
					settings.ContextStatus = status.GetString() ?? "";
				}
				if(root.TryGetProperty("cellConditions", out JsonElement cells) && cells.ValueKind == JsonValueKind.Object) {
					foreach(JsonProperty property in cells.EnumerateObject()) {
						string key = property.Name.Trim().ToUpperInvariant();
						string value = property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() ?? "" : "";
						if(key.Length > 0 && value.Length > 0) {
							settings.CellConditions[key] = value;
						}
					}
				}
				log($"Import: context plan loaded ({settings.CellConditions.Count} cell rule(s), status {settings.ContextStatus}).");
			} catch(Exception ex) {
				log("Import: warning: the context plan could not be read: " + ex.Message);
			}
		}

		private static int ReadPackScale(string outFolder, bool minimal)
		{
			string hires = Path.Combine(outFolder, "hires.txt");
			if(!minimal && File.Exists(hires)) {
				foreach(string line in File.ReadLines(hires)) {
					if(line.StartsWith("<scale>", StringComparison.Ordinal) && int.TryParse(line.Substring(7).Trim(), out int scale) && scale >= 1 && scale <= 10) {
						return scale;
					}
				}
			}
			return 4;
		}

		private static void WriteHires(string path, string sheetName, List<HdStudioArtwork.Cell> cells, int scale, NesRomData rom, bool minimal, string extraCondition, Action<string> log)
		{
			List<string> lines = new();
			if(!minimal && File.Exists(path)) {
				lines.AddRange(File.ReadAllLines(path));
			} else {
				lines.Add("<ver>109");
				lines.Add($"<scale>{scale}");
				lines.Add("<supportedRom>" + rom.Sha1);
			}

			List<string> conditionErrors = new();
			List<string> conditions = HdStudioArtwork.GetCustomConditionDefinitions(extraCondition, conditionErrors);
			foreach(string error in conditionErrors) {
				log("Import: condition error: " + error);
			}
			if(conditions.Count > 0) {
				int insertCondition = lines.FindIndex(l => l.StartsWith("<supportedRom>", StringComparison.Ordinal));
				lines.InsertRange(insertCondition < 0 ? lines.Count : insertCondition + 1, conditions);
			}

			int imageIndex = lines.Count(l => l.StartsWith("<img>", StringComparison.Ordinal));
			int lastImg = -1;
			int firstTile = -1;
			for(int i = 0; i < lines.Count; i++) {
				if(lines[i].StartsWith("<img>", StringComparison.Ordinal)) lastImg = i;
				if(firstTile < 0 && lines[i].StartsWith("<tile>", StringComparison.Ordinal)) firstTile = i;
			}
			if(lastImg < 0) {
				lastImg = firstTile >= 0 ? firstTile - 1 : lines.Count - 1;
			}

			StringBuilder tileBlock = new();
			foreach(HdStudioArtwork.Cell cell in cells) {
				tileBlock.Append(cell.Condition);
				tileBlock.Append("<tile>");
				tileBlock.Append(imageIndex).Append(',');
				tileBlock.Append(cell.Key).Append(',');
				tileBlock.Append(string.IsNullOrEmpty(cell.Palette) ? "FF000000" : cell.Palette).Append(',');
				tileBlock.Append(cell.X).Append(",0,1,N").Append('\n');
			}
			lines.Insert(lastImg + 1, "<img>" + sheetName);
			lines.Insert(lastImg + 2, tileBlock.ToString().TrimEnd('\n'));
			File.WriteAllLines(path, lines, new UTF8Encoding(false));
			log($"Import: {cells.Count} exact tile entries written to {path}.");
		}

		private static string WriteManifest(string folder, string slug, Options options, HdStudioCatalogAsset asset, List<HdStudioArtwork.Cell> cells, string sheetName, int width, int height, int targetWidth, int targetHeight, int scale)
		{
			string path = Path.Combine(folder, slug + ".json");
			using(FileStream stream = File.Create(path)) {
				using Utf8JsonWriter json = new(stream, new JsonWriterOptions() { Indented = true });
				json.WriteStartObject();
				json.WriteString("assetId", asset.Id);
				json.WriteString("assetName", asset.Name);
				json.WriteString("sourceImage", options.ImagePath);
				json.WriteString("sheet", sheetName);
				json.WriteNumber("packScale", scale);
				json.WriteNumber("originalWidth", width);
				json.WriteNumber("originalHeight", height);
				json.WriteNumber("targetWidth", targetWidth);
				json.WriteNumber("targetHeight", targetHeight);
				json.WriteBoolean("removeBackground", options.RemoveBackground);
				json.WriteBoolean("keepLargestComponent", options.KeepLargestComponent);
				json.WriteString("fit", options.Fit);
				json.WriteString("anchor", options.Anchor);
				json.WriteBoolean("allPaletteVariants", options.AllPaletteVariants);
				json.WriteStartArray("tiles");
				foreach(HdStudioArtwork.Cell cell in cells) {
					json.WriteStartObject();
					json.WriteString("key", cell.Key);
					json.WriteString("palette", cell.Palette);
					json.WriteString("condition", cell.Condition);
					json.WriteNumber("sheetX", cell.X);
					json.WriteEndObject();
				}
				json.WriteEndArray();
				json.WriteEndObject();
			}
			return path;
		}
	}
}
