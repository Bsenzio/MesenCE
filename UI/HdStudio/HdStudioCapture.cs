using Mesen.Config;
using Mesen.Config.Shortcuts;
using Mesen.Debugger.Utilities;
using Mesen.Interop;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;

namespace Mesen.HdStudio
{
	/// <summary>
	/// HD Studio, stage 1: headless HD pack capture + analysis report.
	///
	/// Usage:
	///   Mesen --hdstudio game.nes [movie.mmo|movie.bk2|movie.fm2] [script.lua] [options]
	///
	/// Options:
	///   --scale=N         HD scale (default 4)
	///   --filter=NAME     Upscaling filter for the generated tiles: xbrz (default), hqx, scale2x, prescale
	///   --frames=N        Frames to run when no movie is given (default 18000 = 5 minutes)
	///   --out=FOLDER      Output folder (default: Mesen's HdPacks folder / ROM name, so the pack is used automatically)
	///   --timeout=SEC     Maximum real time in seconds (default 1800)
	///   --log=FILE        Also write the console messages to this file (Mesen is a windowed program)
	///   --reportonly      Only regenerate the report from an existing capture
	///   --generate        Fully automatic: plays the game with the built-in explorer (unless a movie/script is given)
	///                     and adds every CHR-ROM tile of the cartridge to the pack, even the ones never displayed
	///   --levels          Visit every level of the game using the level select cheats of the built-in cheat database
	///                     (one run per level, frames per level = --frames, default 900)
	///   --sweep           With --levels: try to reveal each whole level by moving the player position in RAM
	///                     (experimental: it works on some games, the level runner is used when it fails)
	///   --maps            Build full level maps with the game's own loader (needs --disasm; SMB3)
	///   --playerforms     Capture every SMB3 player suit plus Death (Small, Super, Fire, Raccoon, Frog, Tanuki,
	///                     Hammer and Tanuki Statue) with named poses and exact sprite palettes
	///   --atlasrender     Render/audit the mapper-aware object-atlas CSVs in HdStudio/sprites (offline)
	///   --assets          Export HdStudio/assets/assets.json (versioned semantic asset schema)
	///   --compile         Rebuild HdStudio/project.hdstudio.json into a standard Mesen pack
	///   --validate        Check the project (dry-run compile) without modifying the pack
	///   --export          Export the project to a distributable pack (see --export-root/--export-to)
	///   --export-root=DIR Export below DIR/<pack name> (default: Documents/RetroArcDo HD Studio/Exports)
	///   --export-to=DIR   Export to an exact destination folder
	///   --export-name=NAME  Proposed pack folder name below the export root
	///   --install         Copy the finished pack into Mesen's HdPacks folder (named after the ROM)
	///   --overwrite       Allow replacing an existing destination (a backup is kept by default)
	///   --no-backup       Do not keep the previous destination after a successful replacement
	///   --discover=MODE   Progressive discovery: quick|deep|replay|assisted (resumable, chunked)
	///   --discover-budget=N  Frames added by this discovery run (default 18000; deep)
	///   --discover-chunk=N   Frames per capture chunk (default 1800)
	///   --discover-seed=N    First deterministic explorer seed (chunks derive further seeds)
	///   --discover-saturation=N  Stop after N chunks without measured growth (deep/quick)
	///   --discover-restart   Ignore the existing discovery session and start again
	///   --slice-sheet=FILE   Slice a sprite sheet into frames (no ROM required)
	///   --grid=COLSxROWS     Sheet grid; frame size can be derived from the sheet
	///   --slice-frame=WxH    Frame size; grid can be derived from the sheet
	///   --slice-margin=N|XxY Sheet outer margin
	///   --slice-spacing=N|XxY Spacing between frames
	///   --slice-trim         Trim fully transparent frame borders (anchors are reported)
	///   --slice-out=DIR      Output folder for sliced frames
	///   --import          Import a user image into one selected asset (requires --asset/--image)
	///   --asset=ID        Semantic asset id, name or atlas id (e.g. 114 for the SMB3 Goomba)
	///   --image=FILE      Any PNG/JPEG/WebP image used as the new appearance
	///   --remove-background / --keep-largest / --bg-tolerance=N / --no-crop
	///   --fit=contain|stretch  --anchor=center|bottom|top|left|right  --padding=N
	///   --import-scale=N  Output scale (2-6); a different scale needs --minimal
	///   --merge-shared    Accept keys shared with other assets (clear conflict message otherwise)
	///   --allow-stale     Write an asset whose keys were never seen in the live evidence
	///   --list-assets     Print captured assets with live occurrences (offline)
	///   --visible         With --list-assets: only assets present in the scene
	///   --scene=N         With --list-assets --visible: sampled checkpoint to inspect
	///   --mirror-conditions  Add standard hmirror/vmirror conditions for flipped occurrences (both axes uses &)
	///   --match-bgpriority  Add the standard bgpriority condition for tiles captured with background priority
	///   --all-palettes    Replace every observed palette variant of the asset (default: first palette only)
	///   --minimal         Write a standalone minimal pack instead of adding to an existing hires.txt
	///   --dry-run         Write previews/sheet/manifest without changing hires.txt
	///   --catalog=FILE    Optional object-id/label/name JSON used by --atlasrender
	///   --demo            Record a short real-Mesen GIF with the HD pack active (SMB3; for the
	///                     repository demo, not a full capture)
	///   --verify          Check the HD pack instead of capturing: plays the game with and without the pack and
	///                     saves screenshots of the same frames side by side (HdStudio/verify/verify.html)
	///   --shots=N         Number of screenshots for --verify (default 4, spread over --frames, default 1200 here)
	///   --verify-at=N     Exact verification frame(s); comma-separated frames replay several captured scenes in
	///                     one HD/original pass (used by the authored-replacement benchmark)
	///   --propose-context=FILE  Analyze the selected asset (--asset=ID) against live evidence and write a
	///                     standard-Mesen context plan with measured intended/unrelated occurrences
	///   --condition-map=FILE    Apply a per-cell standard condition plan generated by --propose-context
	/// </summary>
	internal static class HdStudioCapture
	{
		private class Options
		{
			public string? RomPath;
			public string? MoviePath;
			public List<string> LuaScripts = new();
			public uint Scale = 4;
			public ScaleFilterType Filter = ScaleFilterType.xBRZ;
			public int Frames = 18000;
			public int Seed;
			public string? OutFolder;
			public string? ProjectFolder;
			public int TimeoutSeconds = 1800;
			public bool ReportOnly;
			public bool Verify;
			public bool Generate;
			public bool Levels;
			public bool Sweep;
			public bool Maps;
			public bool PlayerForms;
			public bool Demo;
			public bool AtlasRender;
			public bool ExportAssets;
			public bool SelfTest;
			public bool Compile;
			public bool Validate;
			public bool Import;
			public string? CatalogPath;
			public string? ImportAsset;
			public string? ImportImage;
			public string? ImportName;
			public string? ImportFit;
			public string? ImportAnchor;
			public int ImportBgTolerance = 40;
			public int ImportPadding;
			public int ImportScale;
			public bool ImportRemoveBg;
			public bool ImportKeepLargest;
			public bool ImportCrop = true;
			public bool ImportMirrorConditions;
			public bool ImportMatchBgPriority;
			public bool ImportAllPalettes;
			public string ImportCondition = "";
			public string ImportConditionMap = "";
			public bool ImportMinimal;
			public bool ImportDryRun;
			public bool ImportMergeShared;
			public bool ImportAllowStale;
			public bool ListAssets;
			public bool AgentList;
			public string? PreviewTo;
			public bool StockCheck;
			public bool ListVisible;
			public int ListScene = -1;
			public string ContextPlanOut = "";
			public bool Export;
			public string? ExportRoot;
			public string? ExportTo;
			public string? ExportName;
			public bool ExportInstall;
			public bool ExportOverwrite;
			public bool ExportNoBackup;
			public bool ExportFull;
			public bool BgScan;
			public string? DiscoverMode;
			public int DiscoverFrames = 18000;
			public int DiscoverChunk = 1800;
			public int DiscoverSeed = 20261124;
			public int DiscoverSaturation = 3;
			public bool DiscoverRestart;
			public bool Archaeology;
			public string ArchMode = "deep";
			public bool ArchDynamic;
			public int ArchFrames = 1800;
			public int ArchAssets = -1;
			public int ArchStreams;
			public bool ArchNoStructural;
			public bool ArchNoResolve;
			public bool ArchCompositionsOnly;
			public int ArchGapSeconds;
			public bool ArchForce;
			public bool ArchSelfTest;
			public string? ArchBatchRoot;
			public string? ArchOutRoot;
			public int ArchParallel;
			public string? ArchEvidence;
			public string? ArchEvidenceMap;
			public string? SheetSlicePath;
			public int SliceColumns;
			public int SliceRows;
			public int SliceFrameWidth;
			public int SliceFrameHeight;
			public int SliceMarginX;
			public int SliceMarginY;
			public int SliceSpacingX;
			public int SliceSpacingY;
			public bool SliceTrim;
			public string? SliceOut;
			public int SpriteId = -1;
			public string? DisasmPath;
			public bool FramesSpecified;
			public int Shots = 4;
			public readonly List<int> VerifyAtFrames = new();
			public bool Live;
			public string LiveMode = HdStudioSamplingModes.Balanced;
			public string? PickPoint;
			public string? PickGroup;
			public int PickSave = -1;
			public string? PickName;
			public List<string> Errors = new();
		}

		public static bool IsHdStudio(string[] args)
		{
			return args.Any(arg => NormalizeSwitch(arg) == "hdstudio");
		}

		public static int Run(string[] args)
		{
			AttachToParentConsole();

			Options opt = ParseArgs(args);
            if(args.Any(arg => arg.Equals("--reconstruct", StringComparison.OrdinalIgnoreCase))) {
                try {
                    if(string.IsNullOrEmpty(opt.RomPath) || string.IsNullOrEmpty(opt.OutFolder)) {
                        Log("Usage: --hdstudio game.nes --reconstruct --out=SOURCE [--build=DEST | --paint-pack=DEST --onnx=MODEL --atlas=PNG ...]");
                        return 1;
                    }
                    var workshopArgs = args.Where(arg => arg.StartsWith("--paint-pack=") || arg.StartsWith("--onnx=") ||
                        arg.StartsWith("--atlas=") || arg.StartsWith("--pose-samples=") || arg.StartsWith("--paint-compositions=") || arg.StartsWith("--build=") || arg == "--merge-shared").ToArray();
                    using var workshop = HdStudioReconstruction.Start(opt.RomPath, opt.OutFolder, workshopArgs);
                    workshop.WaitForExit();
                    return workshop.ExitCode;
                } catch(Exception ex) { Log("Reconstruction: " + ex.Message); return 1; }
            }

			if(!string.IsNullOrWhiteSpace(opt.ContextPlanOut)) {
				string packFolder = Path.GetFullPath(opt.OutFolder ?? ".", Program.OriginalFolder);
				if(string.IsNullOrWhiteSpace(opt.ImportAsset)) {
					Log("Context: --asset=ID is required with --propose-context.");
					return 1;
				}
				return HdStudioContextPlanner.WritePlan(packFolder, opt.ImportAsset, opt.ContextPlanOut, Log);
			}
			if(opt.SelfTest) {
				//No ROM/emulator is involved: verify geometry, segmentation and adaptation rules.
				return HdStudioSelfTest.Run(Log);
			}
			if(opt.ArchSelfTest) {
				//No commercial ROM/emulator is involved: synthetic cartridge + evidence graph fixtures.
				return HdStudioArchaeologySelfTest.Run(Log);
			}
			if(opt.SheetSlicePath != null) {
				//Offline sprite-sheet slicing: no ROM or emulator is involved.
				try {
					List<HdStudioSliceFrame> frames = HdStudioSheetSlicer.Slice(new HdStudioSliceOptions() {
						ImagePath = opt.SheetSlicePath,
						OutputFolder = opt.SliceOut ?? "",
						Columns = opt.SliceColumns,
						Rows = opt.SliceRows,
						FrameWidth = opt.SliceFrameWidth,
						FrameHeight = opt.SliceFrameHeight,
						MarginX = opt.SliceMarginX,
						MarginY = opt.SliceMarginY,
						SpacingX = opt.SliceSpacingX,
						SpacingY = opt.SliceSpacingY,
						TrimTransparent = opt.SliceTrim
					}, Log);
					foreach(HdStudioSliceFrame frame in frames) {
						Log($"  frame {frame.Index}: {frame.Width}x{frame.Height} from ({frame.X},{frame.Y}) -> {frame.Path}");
					}
					return 0;
				} catch(Exception ex) {
					Log("Error: " + ex.Message);
					return 1;
				}
			}
			if(opt.PickPoint != null || opt.PickGroup != null) {
				//Offline hardware-aware picking: reads the paused live frame and resolves the
				//real OAM/CHR data. No emulator instance is needed.
				string folder = opt.OutFolder ?? (opt.RomPath != null
					? Path.Combine(ConfigManager.HdPackFolder, Path.GetFileNameWithoutExtension(opt.RomPath))
					: "");
				HdStudioPicking.PauseFrame? frame = HdStudioPicking.PauseFrame.Load(folder);
				if(frame == null) {
					Log("Error: no paused live frame at " + Path.Combine(folder, HdStudioReport.StudioFolderName, "live", HdStudioPicking.PauseFileName));
					return 1;
				}
				string point = opt.PickGroup ?? opt.PickPoint!;
				string[] coords = point.Split(',');
				if(coords.Length != 2 || !int.TryParse(coords[0], out int px) || !int.TryParse(coords[1], out int py)) {
					Log("Error: the pick point must be X,Y in NES pixels.");
					return 1;
				}
				List<HdStudioPicking.PickCandidate> candidates = HdStudioPicking.GetCandidates(frame, px, py, Array.Empty<uint>());
				HdStudioCatalogAsset? target = null;
				if(opt.PickGroup != null) {
					HdStudioPicking.PickCandidate merged = new() {
						Kind = "manualComposition",
						Name = opt.PickName ?? ("Manual composition at " + px + "," + py),
						Detail = "CLI grouped all sprite candidates at the point",
						Confidence = 1.0
					};
					foreach(HdStudioPicking.PickCandidate candidate in candidates) {
						merged.Sprites.AddRange(candidate.Sprites);
						merged.Background.AddRange(candidate.Background);
					}
					target = HdStudioPicking.BuildManualComposition(merged, frame, Array.Empty<uint>());
				} else if(opt.PickSave >= 0 && opt.PickSave < candidates.Count) {
					target = candidates[opt.PickSave].Asset;
				}

				Log($"Pick frame {frame.Frame}: {frame.Sprites.Count} hardware sprite parts, {frame.Background.Count} background cells.");
				for(int i = 0; i < candidates.Count; i++) {
					HdStudioPicking.PickCandidate candidate = candidates[i];
					Log($"  [{i}] {candidate.Kind}: {candidate.Name} - {candidate.Width}x{candidate.Height}, {candidate.Sprites.Count} sprite(s), {candidate.Background.Count} bg cell(s), confidence {candidate.Confidence:0.00}");
				}
				if(target == null) {
					return candidates.Count > 0 ? 0 : 2;
				}
				if(!string.IsNullOrWhiteSpace(opt.PickName)) {
					target.Name = opt.PickName!;
				}
				string saved = HdStudioPicking.SavePickedAsset(folder, target, Log);
				Log("Picked asset: " + target.Id + " -> " + saved);
				return 0;
			}

			if(opt.Archaeology && opt.ArchBatchRoot != null) {
				if(opt.Errors.Count > 0) {
					foreach(string error in opt.Errors) {
						Log("Error: " + error);
					}
					return -1;
				}
				string outRoot = opt.ArchOutRoot ?? Path.Combine(Program.OriginalFolder, "archaeology-batch");
				HdStudioArchaeologyOptions batchOptions = BuildArchaeologyOptions(opt);
				HdStudioArchaeologyBatchResult batch = HdStudioArchaeologyBatch.Run(opt.ArchBatchRoot!, outRoot, batchOptions,
					opt.ArchParallel > 0 ? opt.ArchParallel : Math.Max(1, Environment.ProcessorCount - 1), Log, CancellationToken.None);
				Log("Archaeology batch: " + batch.Attempted + " attempted, " + batch.Completed + " complete, " +
					batch.Unsupported + " unsupported, " + batch.Errors + " errors, " + batch.Skipped + " skipped -> " + batch.SummaryPath);
				return batch.Errors == 0 ? 0 : 1;
			}

			if(opt.Errors.Count > 0 || opt.RomPath == null) {
				foreach(string error in opt.Errors) {
					Log("Error: " + error);
				}
				if(opt.RomPath == null) {
					Log("Error: no ROM file was specified.");
				}
				PrintUsage();
				return -1;
			}

			ConfigManager.DisableSaveSettings = true;
			string packName = Path.GetFileNameWithoutExtension(opt.RomPath).Trim();
			if(packName.Length == 0) {
				packName = "HD Studio game";
			}
			string outFolder = opt.OutFolder ?? Path.Combine(ConfigManager.HdPackFolder, packName);
			Directory.CreateDirectory(outFolder);

			if(opt.Archaeology) {
				HdStudioArchaeologyOptions archaeology = BuildArchaeologyOptions(opt);
				HdStudioArchaeologyResult result = HdStudioArchaeology.Run(opt.RomPath!, outFolder, archaeology,
					ConfigManager.Config.Nes.UserPalette, Log, null, CancellationToken.None);
				foreach(string error in result.Errors) {
					Log("Archaeology error: " + error);
				}
				if(result.Success) {
					Log("RetroArchaeology complete: " + result.UniquePatterns + " unique patterns, " +
						result.RuntimeObservedPatterns + " observed, " + result.AssetsExposed + " catalog assets, " +
						result.GapsResolved + " gaps resolved (" + result.GapsPartiallyResolved + " partial, " +
						result.GapsUnresolved + " unresolved), " + result.Seconds.ToString("0.0", CultureInfo.InvariantCulture) + " s.");
					Log("Graph: " + result.GraphPath);
					Log("Catalog: " + result.CatalogPath);
					return 0;
				}
				Log("RetroArchaeology stopped: " + result.StopReason);
				return result.StopReason == "unsupported" ? 0 : 1;
			}

			if(opt.DiscoverMode != null) {
				//Progressive discovery scheduler: runs resumable capture chunks, exports the
				//catalog after each chunk and records coverage growth and the stopping reason.
				string projectPath = HdStudioProject.GetDefaultPath(outFolder);
				HdStudioProject project = File.Exists(projectPath)
					? HdStudioProject.Load(projectPath)
					: HdStudioProject.Create(opt.RomPath!, outFolder, (int)opt.Scale, Log);
				if(!File.Exists(projectPath)) {
					project.Save(projectPath);
				}
				HdStudioDiscoveryOptions discovery = new() {
					Mode = opt.DiscoverMode!,
					Frames = opt.DiscoverFrames,
					ChunkFrames = opt.DiscoverChunk,
					Seed = opt.DiscoverSeed,
					SaturationChunks = opt.DiscoverSaturation,
					TimeoutSeconds = opt.TimeoutSeconds,
					Scale = (int)opt.Scale,
					MoviePath = opt.MoviePath ?? "",
					LuaScriptPath = opt.LuaScripts.FirstOrDefault() ?? "",
					Restart = opt.DiscoverRestart
				};
				HdStudioDiscoveryResult discoveryResult = HdStudioDiscovery.RunAsync(project, discovery, Log, null, CancellationToken.None).GetAwaiter().GetResult();
				foreach(string error in discoveryResult.Errors) {
					Log("Discovery error: " + error);
				}
				Log("Discovery session: " + discoveryResult.SessionPath);
				return discoveryResult.Success ? 0 : 1;
			}

			if(opt.SpriteId >= 0) {
				//Internal mode for the sprite atlas: one object per run, no HD recording/report.
				return HdStudioSpriteAtlas.RunOne(opt.RomPath!, opt.SpriteId, outFolder, Log);
			}

			if(opt.PlayerForms) {
				//SMB3-specific: force every player suit and animation frame through the game's drawing code.
				return HdStudioPlayerAtlas.RunAll(opt.RomPath!, outFolder, ConfigManager.Config.Nes.UserPalette, Log);
			}

			if(opt.AtlasRender) {
				//Offline: render/audit the mapper-aware CSV captures. This never runs the emulator,
				//so it can be repeated while reviewing an atlas.
				return HdStudioAtlas.Render(opt.RomPath!, outFolder, opt.CatalogPath, ConfigManager.Config.Nes.UserPalette, Log);
			}

			if(opt.ExportAssets) {
				//Offline: convert the generic metasprites, SMB3 atlas and player forms into the
				//versioned game-independent asset schema.
				return HdStudioAssets.Export(opt.RomPath!, outFolder, Log);
			}

			if(opt.PreviewTo != null) {
				HdStudioCatalog catalog = HdStudioCatalog.Load(outFolder);
				var asset = catalog.Assets.FirstOrDefault(a => a.Id == opt.ImportAsset);
				if(asset == null) { Log("Unknown asset id."); return 1; }
				string image = HdStudioCatalog.EnsureOriginalPreview(catalog, asset, ConfigManager.Config.Nes.UserPalette);
				if(!File.Exists(image)) { Log("Original preview unavailable."); return 1; }
				File.Copy(image, opt.PreviewTo);
				return 0;
			}

			if(opt.StockCheck) {
				var project = HdStudioProject.Load(HdStudioProject.GetDefaultPath(outFolder));
				var gate = HdStudioStockGate.Run(project, Log);
				Log(gate.Describe());
				return gate.Status == HdStudioStockGate.Passed ? 0 : 1;
			}

			if(opt.ListAssets) {
				//Offline: list captured assets with live occurrences so an object can be
				//picked from the command line. No ROM/emulator run is required.
				return HdStudioAssetList.Run(opt.RomPath!, outFolder, opt.ListVisible,
					opt.ListScene, Log, opt.AgentList);
			}

			if(opt.Compile || opt.Validate) {
				//Offline: rebuild the project into a standard Mesen pack. This is the same
				//compiler the Studio window uses; --validate is a dry run that reports errors
				//(ROM identity, missing artwork, mixed scales, context conflicts) without
				//touching the pack.
				string projectFolder = opt.ProjectFolder ?? outFolder;
				if(!File.Exists(HdStudioProject.GetDefaultPath(projectFolder))) {
					//--out is the export target for --minimal; the editable project still
					//lives in the ROM's normal HdPack folder.
					projectFolder = Path.Combine(ConfigManager.HdPackFolder, packName);
				}
				string projectPath = HdStudioProject.GetDefaultPath(projectFolder);
				if(!File.Exists(projectPath)) {
					Log("Error: no HD Studio project was found: " + projectPath);
					return -1;
				}
				try {
					HdStudioProject project = HdStudioProject.Load(projectPath);
					bool minimal = opt.ImportMinimal;
					HdStudioCompileResult result = HdStudioCompiler.Compile(project, Log, minimal, minimal ? outFolder : null, opt.ImportDryRun || opt.Validate);
					return result.Success ? 0 : 1;
				} catch(Exception ex) {
					Log("Error: the project could not be compiled: " + ex.Message);
					return -1;
				}
			}

			if(opt.Export) {
				//Offline: compile the project into a distributable pack in a user-selected folder.
				//The build is staged and validated before it replaces anything.
				string projectFolder = opt.ProjectFolder ?? outFolder;
				if(!File.Exists(HdStudioProject.GetDefaultPath(projectFolder))) {
					projectFolder = Path.Combine(ConfigManager.HdPackFolder, packName);
				}
				string projectPath = HdStudioProject.GetDefaultPath(projectFolder);
				if(!File.Exists(projectPath)) {
					Log("Error: no HD Studio project was found: " + projectPath);
					return -1;
				}
				try {
					HdStudioProject project = HdStudioProject.Load(projectPath);
					HdStudioExportOptions exportOptions = new() {
						RootFolder = opt.ExportRoot ?? "",
						DestinationFolder = opt.ExportTo ?? "",
						PackName = opt.ExportName ?? "",
						Minimal = opt.ImportMinimal && !opt.ExportFull,
						InstallIntoMesen = opt.ExportInstall,
						OverwriteExisting = opt.ExportOverwrite,
						KeepBackup = !opt.ExportNoBackup,
						DryRun = opt.ImportDryRun
					};
					HdStudioExportResult exportResult = HdStudioExport.Export(project, exportOptions, Log);
					if(exportResult.Success) {
						Log("Export destination: " + exportResult.FinalFolder);
						if(!string.IsNullOrWhiteSpace(exportResult.InstalledFolder)) {
							Log("Installed pack: " + exportResult.InstalledFolder);
						}
					}
					return exportResult.Success ? 0 : 1;
				} catch(Exception ex) {
					Log("Error: the project could not be exported: " + ex.Message);
					return -1;
				}
			}

			if(opt.Import) {
				//Offline: process one whole object image, segment it into its original tile grid
				//and write standard Mesen HD-pack tile entries.
				return HdStudioImporter.Run(opt.RomPath!, outFolder, new HdStudioImporter.Options() {
					AssetId = opt.ImportAsset ?? "",
					ImagePath = opt.ImportImage ?? "",
					ImportName = opt.ImportName ?? "",
					RemoveBackground = opt.ImportRemoveBg,
					BackgroundTolerance = opt.ImportBgTolerance,
					KeepLargestComponent = opt.ImportKeepLargest,
					Crop = opt.ImportCrop,
					Fit = opt.ImportFit ?? "contain",
					Anchor = opt.ImportAnchor ?? "center",
					Padding = opt.ImportPadding,
					PackScale = opt.ImportScale,
					MirrorConditions = opt.ImportMirrorConditions,
					MatchBackgroundPriority = opt.ImportMatchBgPriority,
					AllPaletteVariants = opt.ImportAllPalettes,
					ExtraCondition = opt.ImportCondition,
					ConditionMapPath = opt.ImportConditionMap,
					Minimal = opt.ImportMinimal,
					DryRun = opt.ImportDryRun,
					MergeShared = opt.ImportMergeShared,
					AllowStale = opt.ImportAllowStale
				}, ConfigManager.Config.Nes.UserPalette, Log);
			}

			if(opt.Demo) {
				int frames = opt.FramesSpecified ? opt.Frames : 600;
				return HdStudioDemo.Run(opt.RomPath!, outFolder, frames, null, Log);
			}

			if(opt.Verify) {
				int frames = opt.FramesSpecified ? opt.Frames : 1200;
				return new HdStudioVerify(opt.RomPath, opt.MoviePath, opt.LuaScripts, opt.Generate, outFolder, frames, opt.Shots, Log, opt.VerifyAtFrames).Run();
			}

			if(opt.Maps) {
				//Standalone mode: run the game's own level loader for each level, paint the maps and
				//write the exact tile usage. It does not capture an HD pack, so it can be repeated
				//without touching the existing pack.
				if(string.IsNullOrWhiteSpace(opt.DisasmPath)) {
					Log("Error: --maps needs the game's disassembly, e.g. --disasm=D:\\MesenHighWork\\disasm\\smb3-master");
					return -1;
				}
				uint[] mapPalette = ConfigManager.Config.Nes.UserPalette;
				int mapResult = HdStudioLevelMaps.Run(opt.RomPath!, opt.DisasmPath!, outFolder, mapPalette, Log);
				if(mapResult != 0) {
					return mapResult;
				}
				try {
					HdStudioReport mapsReport = new(outFolder, mapPalette, Log, opt.DisasmPath);
					string reportPath = mapsReport.Generate(opt.RomPath!);
					Log("Report: " + reportPath);
				} catch(Exception ex) {
					Log("Error while generating the report: " + ex);
					return -2;
				}
				return 0;
			}

			if(opt.Levels) {
				//A level sweep always includes every CHR-ROM tile: the levels that could not be visited
				//still end up in the pack (with the palettes found in the ROM)
				opt.Generate = true;
			}

			if(!opt.ReportOnly) {
				int result = opt.Levels ? CaptureLevels(opt, outFolder) : Capture(opt, outFolder);
				if(result != 0) {
					return result;
				}
			}

			try {
				uint[] palette = ConfigManager.Config.Nes.UserPalette;
				HdStudioReport report = new(outFolder, palette, Log, opt.DisasmPath);
				string reportPath = report.Generate(opt.RomPath);
				Log("Report: " + reportPath);
			} catch(Exception ex) {
				//Full exception helps diagnose malformed-header/mapper cases that only
				//fail while drawing the report sheet. The message alone loses the frame.
				Log("Error while generating the report: " + ex);
				return -2;
			}

			return 0;
		}

		private static int Capture(Options opt, string outFolder)
		{
			EmuApi.InitDll();
			ConfigManager.Config.ApplyConfig();

			EmuApi.InitializeEmu(ConfigManager.HomeFolder, IntPtr.Zero, IntPtr.Zero, true, true, true, true);
			EmuApi.Pause();
			ConfigApi.SetEmulationFlag(EmulationFlags.ConsoleMode, true);

			Log($"Loading {opt.RomPath}");
			if(!EmuApi.LoadRom(opt.RomPath!, string.Empty)) {
				Log("Error: the ROM could not be loaded.");
				EmuApi.Release();
				return -1;
			}

			if(EmuApi.GetRomInfo().ConsoleType != ConsoleType.Nes) {
				Log("Error: HD packs are only supported for NES games.");
				EmuApi.Stop();
				EmuApi.Release();
				return -1;
			}

			if(opt.LuaScripts.Count > 0) {
				DebugWorkspaceManager.Load();
				foreach(string luaScript in opt.LuaScripts) {
					string script = File.ReadAllText(luaScript);
					string path = (Path.GetDirectoryName(luaScript) ?? Program.OriginalFolder) + Path.DirectorySeparatorChar;
					_scriptIds.Add(DebugApi.LoadScript(luaScript, path, script));
					Log($"Lua script loaded: {luaScript}");
				}
			} else if(opt.Generate && opt.MoviePath == null && !opt.Live) {
				//Generate mode without a movie/script: the built-in deep explorer plays the whole game with savestates
				DebugWorkspaceManager.Load();
				string explorer = GetBuiltInExplorer("explore_deep.lua");
				if(opt.Seed > 0) {
					//The explorer is deterministic. A different seed explores a different but
					//reproducible sequence, which is how resumable discovery chunks add coverage.
					explorer = System.Text.RegularExpressions.Regex.Replace(explorer, @"local SEED = \d+", "local SEED = " + opt.Seed.ToString(CultureInfo.InvariantCulture));
				}
				_scriptIds.Add(DebugApi.LoadScript("explore_deep.lua", ConfigManager.HomeFolder + Path.DirectorySeparatorChar, explorer));
				Log("Built-in deep explorer loaded (explores the game automatically with savestates" + (opt.Seed > 0 ? ", seed " + opt.Seed : "") + ")");
			}

			if(opt.Live) {
				//Automated validation / headless live capture: the same script the Studio
				//loads into the interactive emulator. Control commands are written to
				//HdStudio/live/control.txt by the caller (or by the test harness).
				ConfigManager.Config.Debug.ScriptWindow.AllowIoOsAccess = true;
				ConfigManager.Config.ApplyConfig();
				DebugWorkspaceManager.Load();
				string liveFolder = Path.Combine(outFolder, HdStudioReport.StudioFolderName, "live");
				Directory.CreateDirectory(liveFolder);
				string control = Path.Combine(liveFolder, "control.txt");
				if(!File.Exists(control)) {
					File.WriteAllText(control, "0|resume\n");
				}
				(int liveSampleEvery, int liveBackgroundEvery, bool liveSingleFrame) = HdStudioSamplingModes.Values(opt.LiveMode);
				string liveScript = GetBuiltInExplorer("live_capture.lua")
					.Replace("__OUTPUT__", liveFolder.Replace("\\", "/"))
					.Replace("__CONTROL__", control.Replace("\\", "/"))
					.Replace("__SAMPLE_EVERY__", liveSampleEvery.ToString(CultureInfo.InvariantCulture))
					.Replace("__BG_SAMPLE_EVERY__", liveBackgroundEvery.ToString(CultureInfo.InvariantCulture))
					.Replace("__CAPTURE_MODE__", opt.LiveMode)
					.Replace("__SINGLE_FRAME__", liveSingleFrame ? "true" : "false")
					.Replace("__MAX_PATTERNS__", ReadLivePatternBudget().ToString(CultureInfo.InvariantCulture));
				_scriptIds.Add(DebugApi.LoadScript("live_capture.lua", Path.Combine(liveFolder, "live_capture.lua"), liveScript));
				Log("Live capture script loaded -> " + liveFolder);

				//Headless validation needs gameplay; load the deep explorer as an input
				//driver only when there is no movie and no explicit user script.
				if(opt.Generate && opt.MoviePath == null && opt.LuaScripts.Count == 0) {
					string explorer = GetBuiltInExplorer("explore_deep.lua");
					if(opt.Seed > 0) {
						explorer = System.Text.RegularExpressions.Regex.Replace(explorer, @"local SEED = \d+", "local SEED = " + opt.Seed.ToString(CultureInfo.InvariantCulture));
					}
					_scriptIds.Add(DebugApi.LoadScript("explore_deep.lua", ConfigManager.HomeFolder + Path.DirectorySeparatorChar, explorer));
					Log("Live validation: deep explorer loaded as an input driver.");
				}
			}

			if(opt.BgScan) {				//Runtime nametable observer: creates editable 16x16 background blocks from
				//observed nametable/attribute/CHR context, including CHR-RAM content keys.
				//The built-in observer is the only script allowed to write a file; the rest of
				//the Lua sandbox remains unchanged.
				ConfigManager.Config.Debug.ScriptWindow.AllowIoOsAccess = true;
				ConfigManager.Config.ApplyConfig();
				DebugWorkspaceManager.Load();
				string studioFolder = Path.Combine(outFolder, HdStudioReport.StudioFolderName);
				Directory.CreateDirectory(studioFolder);
				string observedPath = Path.Combine(studioFolder, "bg_observed.tsv");
				string observer = GetBuiltInExplorer("bg_observe.lua").Replace("__OUTPUT__", observedPath.Replace("\\", "/"));
				_scriptIds.Add(DebugApi.LoadScript("bg_observe.lua", ConfigManager.HomeFolder + Path.DirectorySeparatorChar, observer));
				Log("Runtime background observer loaded -> " + observedPath);
			}

			ConfigApi.SetEmulationFlag(EmulationFlags.MaximumSpeed, true);

			if(opt.MoviePath != null) {
				Log($"Playing movie {opt.MoviePath}");
				Log(CheckMovieRom(opt.RomPath!, opt.MoviePath));
				RecordApi.MoviePlay(opt.MoviePath);
			}

			EmuApi.Resume();

			//Start recording once the movie (if any) has reset/started the game,
			//otherwise the power cycle done by the movie player would discard the recorder.
			Stopwatch sw = Stopwatch.StartNew();
			while(GetFrameCount() < 2 && sw.ElapsedMilliseconds < 10000) {
				Thread.Sleep(5);
			}

			//Start the recorder while paused (at a frame boundary): starting it in the middle of
			//a frame leaves stale sprite data in the builder and produces tiles with wrong palettes
			EmuApi.Pause();
			while(!EmuApi.IsPaused() && sw.ElapsedMilliseconds < 15000) {
				Thread.Sleep(1);
			}
			StartRecording(outFolder, opt);
			uint startFrame = GetFrameCount();
			EmuApi.Resume();
			Log($"Recording HD pack at {opt.Scale}x ({opt.Filter}) into {outFolder}");

			bool movieStarted = opt.MoviePath != null && RecordApi.MoviePlaying();
			if(opt.MoviePath != null && !movieStarted) {
				Log("Warning: the movie is not playing (incompatible file?), running for the frame limit instead.");
			}

			//Count the emulated frames from the differences between two polls: the frame counter goes back
			//when a savestate is loaded (the deep explorer does it every few seconds)
			long frames = 0;
			uint lastFrameCount = startFrame;
			int lastProgress = -1;
			while(sw.Elapsed.TotalSeconds < opt.TimeoutSeconds) {
				Thread.Sleep(50);
				if(!EmuApi.IsRunning()) {
					break;
				}

				uint frameCount = GetFrameCount();
				frames += frameCount >= lastFrameCount ? frameCount - lastFrameCount : 1;
				lastFrameCount = frameCount;
				if(movieStarted) {
					if(!RecordApi.MoviePlaying()) {
						break;
					}
				} else if(frames >= opt.Frames) {
					break;
				} else if(opt.Live && IsLiveCaptureStopped(outFolder)) {
					//The live Lua script marks itself stopped after the caller's pause/stop
					//commands have been written. Saving immediately keeps the pack valid
					//and removes a multi-second idle wait from every automated capture.
					break;
				}

				int progress = (int)(sw.Elapsed.TotalSeconds / 30);
				if(progress != lastProgress) {
					lastProgress = progress;
					Log($"  {frames:N0} frames captured...");
					PrintScriptLogs();
				}
			}

			if(sw.Elapsed.TotalSeconds >= opt.TimeoutSeconds) {
				Log("Warning: timeout reached, saving what was captured so far.");
			}

			EmuApi.Pause();
			PrintScriptLogs();
			Log($"Capture finished: {frames:N0} frames. Saving HD pack...");
			EmuApi.ExecuteShortcut(new ExecuteShortcutParams() { Shortcut = EmulatorShortcut.StopRecordHdPack });

			if(RecordApi.MoviePlaying()) {
				RecordApi.MovieStop();
			}
			EmuApi.Stop();
			EmuApi.Release();
			return 0;
		}

		/// <summary>
		/// Level sweep: the cheat database says how to start the game on each level (e.g. Batman's
		/// "Start on stage 2-1" = 0400:06). The game is reset with that cheat active, played for a while,
		/// and everything is merged into the same HD pack. Without cheats nothing can be done here, so
		/// the normal exploration runs instead.
		/// </summary>
		private static int CaptureLevels(Options opt, string outFolder)
		{
			EmuApi.InitDll();
			ConfigManager.Config.ApplyConfig();

			EmuApi.InitializeEmu(ConfigManager.HomeFolder, IntPtr.Zero, IntPtr.Zero, true, true, true, true);
			EmuApi.Pause();
			ConfigApi.SetEmulationFlag(EmulationFlags.ConsoleMode, true);

			Log($"Loading {opt.RomPath}");
			if(!EmuApi.LoadRom(opt.RomPath!, string.Empty)) {
				Log("Error: the ROM could not be loaded.");
				EmuApi.Release();
				return -1;
			}

			if(EmuApi.GetRomInfo().ConsoleType != ConsoleType.Nes) {
				Log("Error: HD packs are only supported for NES games.");
				EmuApi.Stop();
				EmuApi.Release();
				return -1;
			}

			List<HdStudioCheats.Level> levels = HdStudioCheats.FindLevelCheats(opt.RomPath!, Log);
			if(levels.Count == 0) {
				//No level select: explore the game with the deep explorer, in this same emulator instance
				//(releasing and initializing again a second time crashes)
				Log("Level sweep: no level select cheats, exploring the game instead.");
				DebugWorkspaceManager.Load();
				_scriptIds.Add(DebugApi.LoadScript("explore_deep.lua", ConfigManager.HomeFolder + Path.DirectorySeparatorChar, GetBuiltInExplorer("explore_deep.lua")));
				ConfigApi.SetEmulationFlag(EmulationFlags.MaximumSpeed, true);

				Stopwatch fsw = Stopwatch.StartNew();
				EmuApi.Resume();
				while(GetFrameCount() < 2 && fsw.ElapsedMilliseconds < 10000) {
					Thread.Sleep(5);
				}
				PauseAndWait(fsw);
				StartRecording(outFolder, opt);
				EmuApi.Resume();
				Log($"Recording HD pack at {opt.Scale}x ({opt.Filter}) into {outFolder}");

				long explored = RunForFrames(opt.Frames, fsw, opt.TimeoutSeconds);
				PauseAndWait(fsw);
				PrintScriptLogs();
				Log($"Capture finished: {explored:N0} frames. Saving HD pack...");
				EmuApi.ExecuteShortcut(new ExecuteShortcutParams() { Shortcut = EmulatorShortcut.StopRecordHdPack });
				EmuApi.Stop();
				EmuApi.Release();
				return 0;
			}

			//The first level always exists, even if the database only lists the ones after it
			levels.Insert(0, new HdStudioCheats.Level() { Description = "Start of the game (no cheat)" });

			int framesPerLevel = opt.FramesSpecified ? opt.Frames : 900;
			if(opt.LuaScripts.Count == 0 && opt.MoviePath == null) {
				DebugWorkspaceManager.Load();
				if(opt.Sweep) {
					//Experimental: find the player position in RAM and walk it through the whole level
					//so the game scrolls and draws every column (see explore_sweep.lua)
					_scriptIds.Add(DebugApi.LoadScript("explore_sweep.lua", ConfigManager.HomeFolder + Path.DirectorySeparatorChar, GetBuiltInExplorer("explore_sweep.lua")));
					Log("Camera sweep loaded (experimental: moves the player in RAM to reveal each level)");
				} else {
					//Level runner: runs right, attacks and jumps, so each level is seen as far as possible.
					//No savestates: they would be invalid after every reset.
					_scriptIds.Add(DebugApi.LoadScript("explore_level.lua", ConfigManager.HomeFolder + Path.DirectorySeparatorChar, GetBuiltInExplorer("explore_level.lua")));
					Log("Level runner loaded (runs through each level)");
				}
			} else if(opt.MoviePath != null) {
				Log("Note: movies are ignored with --levels (each level restarts the game).");
			}

			ConfigApi.SetEmulationFlag(EmulationFlags.MaximumSpeed, true);

			//Start the game once and the recorder at a frame boundary (as in a normal capture)
			EmuApi.Resume();
			Stopwatch sw = Stopwatch.StartNew();
			while(GetFrameCount() < 2 && sw.ElapsedMilliseconds < 10000) {
				Thread.Sleep(5);
			}
			EmuApi.Pause();
			while(!EmuApi.IsPaused() && sw.ElapsedMilliseconds < 15000) {
				Thread.Sleep(1);
			}
			StartRecording(outFolder, opt);
			Log($"Recording HD pack at {opt.Scale}x ({opt.Filter}) into {outFolder}");
			Log($"Level sweep: {levels.Count} levels x {framesPerLevel} frames (use --frames=N to change it)");

			string levelsFolder = Path.Combine(outFolder, HdStudioReport.StudioFolderName, "levels");
			Directory.CreateDirectory(levelsFolder);

			int captured = 0;
			long totalFrames = 0;
			for(int i = 0; i < levels.Count; i++) {
				if(sw.Elapsed.TotalSeconds >= opt.TimeoutSeconds) {
					Log("Warning: timeout reached, the remaining levels are skipped (increase --timeout).");
					break;
				}

				HdStudioCheats.Level level = levels[i];
				PauseAndWait(sw);

				//Apply the cheat, then reset: the game reads its level number while starting
				EmuApi.ClearCheats();
				if(level.HasCheat) {
					InteropCheatCode[] codes = HdStudioCheats.ToInteropCodes(level);
					EmuApi.SetCheats(codes, (uint)codes.Length);
				}
				Log($"[{i + 1}/{levels.Count}] {level.Description}" + (level.HasCheat ? $"  ({level.CodesText})" : ""));
				EmuApi.ExecuteShortcut(new ExecuteShortcutParams() { Shortcut = EmulatorShortcut.Reset });
				EmuApi.Resume();

				//One screenshot early (the game on that level) and one at the end (how far the runner got)
				int earlyFrames = Math.Max(120, framesPerLevel / 4);
				totalFrames += RunForFrames(earlyFrames, sw, opt.TimeoutSeconds);
				PauseAndWait(sw);
				PrintScriptLogs();
				SaveLevelScreenshot(levelsFolder, i, level, "start");
				EmuApi.Resume();

				totalFrames += RunForFrames(framesPerLevel - earlyFrames, sw, opt.TimeoutSeconds);
				captured++;

				PauseAndWait(sw);
				PrintScriptLogs();
				SaveLevelScreenshot(levelsFolder, i, level, "end");
			}

			EmuApi.ClearCheats();
			EmuApi.Pause();
			PrintScriptLogs();
			Log($"Level sweep finished: {captured} levels, {totalFrames:N0} frames. Saving HD pack...");
			EmuApi.ExecuteShortcut(new ExecuteShortcutParams() { Shortcut = EmulatorShortcut.StopRecordHdPack });

			EmuApi.Stop();
			EmuApi.Release();
			return 0;
		}

		/// <summary>Runs the emulator for a given number of frames, counting differences (a reset goes back to 0)</summary>
		private static long RunForFrames(int frames, Stopwatch sw, int timeoutSeconds)
		{
			long counted = 0;
			uint last = GetFrameCount();
			while(counted < frames && sw.Elapsed.TotalSeconds < timeoutSeconds) {
				Thread.Sleep(20);
				if(!EmuApi.IsRunning()) {
					break;
				}

				uint current = GetFrameCount();
				counted += current >= last ? current - last : 1;
				last = current;
			}
			return counted;
		}

		private static void PauseAndWait(Stopwatch sw)
		{
			EmuApi.Pause();
			while(!EmuApi.IsPaused() && sw.ElapsedMilliseconds < 15000) {
				Thread.Sleep(1);
			}
		}

		private static void SaveLevelScreenshot(string folder, int index, HdStudioCheats.Level level, string suffix)
		{
			try {
				string name = new string(level.Description.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());
				string file = Path.Combine(folder, $"{index:00}_{name}_{suffix}.png");
				if(HdStudioSaveScreenshot(file)) {
					Log("  screenshot: " + file);
				}
			} catch {
				//A screenshot is only evidence for the user, never a reason to fail
			}
		}

		[DllImport(EmuApi.DllName)]
		[return: MarshalAs(UnmanagedType.I1)]
		private static extern bool HdStudioSaveScreenshot([MarshalAs(UnmanagedType.LPUTF8Str)] string filename);

		private static void StartRecording(string outFolder, Options opt)		{
			bool hasChrRam = EmuApi.GetGameMemorySize(MemoryType.NesChrRam) > 0;
			HdPackBuilderOptions options = new() {
				SaveFolder = outFolder,
				FilterType = opt.Filter,
				Scale = opt.Scale,
				ChrRamBankSize = hasChrRam ? ConfigManager.Config.HdPackBuilder.ChrRamBankSize : 0x1000,
				UseLargeSprites = false,
				SortByUsageFrequency = true,
				GroupBlankTiles = true,
				IgnoreOverscan = false,
				IncludeAllChrTiles = opt.Generate
			};

			IntPtr optionsPtr = Marshal.AllocHGlobal(Marshal.SizeOf(options));
			try {
				Marshal.StructureToPtr(options, optionsPtr, false);
				EmuApi.ExecuteShortcut(new ExecuteShortcutParams() {
					Shortcut = EmulatorShortcut.StartRecordHdPack,
					ParamPtr = optionsPtr
				});
			} finally {
				Marshal.DestroyStructure<HdPackBuilderOptions>(optionsPtr);
				Marshal.FreeHGlobal(optionsPtr);
			}
		}

		/// <summary>
		/// Compares the ROM with the one the movie was recorded with. BizHawk stores the SHA-1 of the whole file
		/// (header included) and FCEUX the MD5 of the ROM without its header; both forms are accepted so a good
		/// dump is never reported as a mismatch. A different ROM version usually makes the movie desync.
		/// </summary>
		public static string CheckMovieRom(string romPath, string moviePath)
		{
			try {
				byte[] rom = File.ReadAllBytes(romPath);
				int headerSize = rom.Length >= 16 && rom[0] == 'N' && rom[1] == 'E' && rom[2] == 'S' && rom[3] == 0x1A ? 16 + ((rom[6] & 0x04) != 0 ? 512 : 0) : 0;
				ReadOnlySpan<byte> romData = rom.AsSpan(headerSize);

				string? expected = null;
				string actual, alternate;
				string ext = Path.GetExtension(moviePath).ToLowerInvariant();
				if(ext == ".bk2") {
					using System.IO.Compression.ZipArchive zip = System.IO.Compression.ZipFile.OpenRead(moviePath);
					var entry = zip.GetEntry("Header.txt");
					if(entry != null) {
						using StreamReader reader = new(entry.Open());
						string? line;
						while((line = reader.ReadLine()) != null) {
							if(line.StartsWith("SHA1 ")) {
								expected = line.Substring(5).Trim().ToUpperInvariant();
							}
						}
					}
					//BizHawk hashes the whole file; older tools used the headerless ROM
					actual = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(rom));
					alternate = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(romData));
				} else if(ext == ".fm2") {
					foreach(string line in File.ReadLines(moviePath)) {
						if(line.StartsWith("|")) {
							break;
						}
						if(line.StartsWith("romChecksum base64:")) {
							expected = Convert.ToHexString(Convert.FromBase64String(line.Substring(19).Trim()));
						}
					}
					actual = Convert.ToHexString(System.Security.Cryptography.MD5.HashData(romData));
					alternate = Convert.ToHexString(System.Security.Cryptography.MD5.HashData(rom));
				} else {
					return "ROM check: not available for this movie format";
				}

				if(expected == null || expected.Trim('0').Length == 0) {
					return "ROM check: the movie does not say which ROM it was recorded with";
				}
				return expected == actual || expected == alternate
					? "ROM check: OK, this is the ROM the movie was recorded with"
					: $"WARNING: this ROM is not the one the movie was recorded with (expected {expected}, got {actual}). The movie will probably desync: find the matching ROM version.";
			} catch(Exception ex) {
				return "ROM check failed: " + ex.Message;
			}
		}

		private static readonly List<int> _scriptIds = new();
		private static readonly Dictionary<int, string> _printedScriptLogs = new();

		/// <summary>Shows the new lines of the Lua scripts' logs (explorer statistics, script errors) in the console</summary>
		private static void PrintScriptLogs()
		{
			foreach(int scriptId in _scriptIds) {
				string log = DebugApi.GetScriptLog(scriptId);
				string previous = _printedScriptLogs.GetValueOrDefault(scriptId, "");
				string newText = log.StartsWith(previous) ? log.Substring(previous.Length) : log;
				foreach(string line in newText.Split('\n', StringSplitOptions.RemoveEmptyEntries)) {
					Log("  [lua] " + line.TrimEnd('\r'));
				}
				_printedScriptLogs[scriptId] = log;
			}
		}

		private static uint GetFrameCount()
		{
			return EmuApi.GetTimingInfo(CpuType.Nes).FrameCount;
		}

		private static bool IsLiveCaptureStopped(string outFolder)
		{
			try {
				string statusPath = Path.Combine(outFolder, HdStudioReport.StudioFolderName, "live", "live-status.json");
				if(!File.Exists(statusPath)) {
					return false;
				}
				using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(statusPath));
				return doc.RootElement.TryGetProperty("stopped", out JsonElement stopped) &&
					stopped.ValueKind == JsonValueKind.True;
			} catch {
				return false;
			}
		}

		/// <summary>Scripts from UI/HdStudio/Scripts, embedded in Mesen.exe (explore.lua or explore_deep.lua)</summary>
		private static int ReadLivePatternBudget()
		{
			string? value = Environment.GetEnvironmentVariable("HDSTUDIO_MAX_LIVE_PATTERNS");
			return int.TryParse(value, out int configured) && configured >= 40000 ? configured : 250000;
		}

		public static string GetBuiltInExplorer(string name = "explore.lua")
		{
			using Stream? stream = typeof(HdStudioCapture).Assembly.GetManifestResourceStream("Mesen.HdStudio." + name);
			if(stream == null) {
				throw new Exception("Built-in explorer script not found");
			}
			using StreamReader reader = new(stream);
			return reader.ReadToEnd();
		}

		private static Options ParseArgs(string[] args)
		{
			Options opt = new();
			foreach(string arg in args) {
				if(arg.StartsWith("-") || (arg.StartsWith("/") && !File.Exists(arg))) {
					string sw = NormalizeSwitch(arg);
					string[] kv = sw.Split('=', 2);
					string name = kv[0].ToLowerInvariant();
					string value = kv.Length > 1 ? kv[1].Trim('"') : "";

					switch(name) {
						case "hdstudio": break;
						case "reportonly": opt.ReportOnly = true; break;
						case "agent-list": opt.ListAssets = opt.AgentList = true; break;
						case "preview-to": opt.PreviewTo = Path.GetFullPath(value, Program.OriginalFolder); break;
						case "stock-check": opt.StockCheck = true; break;
						case "verify": opt.Verify = true; break;
						case "generate": opt.Generate = true; break;
						case "bgscan": opt.BgScan = true; break;
						case "live": opt.Live = true; break;
						case "live-mode": opt.LiveMode = HdStudioSamplingModes.Normalize(value); break;
						case "pick": opt.PickPoint = value; break;
						case "pick-group": opt.PickGroup = value; break;
						case "pick-save":
							if(!int.TryParse(value, out opt.PickSave)) {
								opt.Errors.Add("invalid pick index: " + value);
							}
							break;
						case "pick-name": opt.PickName = value; break;
						case "levels": opt.Levels = true; break;
						case "sweep": opt.Sweep = true; break;
						case "maps": opt.Maps = true; break;
						case "playerforms": opt.PlayerForms = true; break;
						case "atlasrender": opt.AtlasRender = true; break;
						case "assets": opt.ExportAssets = true; break;
						case "selftest": opt.SelfTest = true; break;
						case "compile": opt.Compile = true; break;
						case "validate": opt.Validate = true; break;
						case "import": opt.Import = true; break;
						case "asset": opt.ImportAsset = value; break;
						case "image": opt.ImportImage = Path.GetFullPath(value, Program.OriginalFolder); break;
						case "import-name": opt.ImportName = value; break;
						case "remove-background": opt.ImportRemoveBg = true; break;
						case "keep-largest": opt.ImportKeepLargest = true; break;
						case "no-crop": opt.ImportCrop = false; break;
						case "fit":
							if(value == "contain" || value == "stretch") {
								opt.ImportFit = value;
							} else {
								opt.Errors.Add("invalid fit (contain|stretch): " + value);
							}
							break;
						case "anchor":
							if(new[] { "center", "bottom", "top", "left", "right" }.Contains(value)) {
								opt.ImportAnchor = value;
							} else {
								opt.Errors.Add("invalid anchor: " + value);
							}
							break;
						case "padding":
							if(int.TryParse(value, out opt.ImportPadding) && opt.ImportPadding >= 0) {
								//valid
							} else {
								opt.Errors.Add("invalid padding: " + value);
							}
							break;
						case "bg-tolerance":
							if(int.TryParse(value, out opt.ImportBgTolerance) && opt.ImportBgTolerance >= 0 && opt.ImportBgTolerance <= 441) {
								//valid
							} else {
								opt.Errors.Add("invalid background tolerance (0-441): " + value);
							}
							break;
						case "import-scale":
							if(int.TryParse(value, out opt.ImportScale) && opt.ImportScale >= 2 && opt.ImportScale <= 6) {
								//valid
							} else {
								opt.Errors.Add("invalid import scale (2-6): " + value);
							}
							break;
						case "mirror-conditions": opt.ImportMirrorConditions = true; break;
						case "match-bgpriority": opt.ImportMatchBgPriority = true; break;
						case "all-palettes": opt.ImportAllPalettes = true; break;
						case "condition": opt.ImportCondition = value; break;
						case "condition-map": opt.ImportConditionMap = Path.GetFullPath(value, Program.OriginalFolder); break;
						case "propose-context": opt.ContextPlanOut = Path.GetFullPath(value, Program.OriginalFolder); break;
						case "minimal": opt.ImportMinimal = true; break;
						case "dry-run": opt.ImportDryRun = true; break;
						case "merge-shared": opt.ImportMergeShared = true; break;
						case "allow-stale": opt.ImportAllowStale = true; break;
						case "list-assets": opt.ListAssets = true; break;
						case "visible": opt.ListVisible = true; break;
						case "scene":
							if(int.TryParse(value, out opt.ListScene) && opt.ListScene > 0) {
								//valid
							} else {
								opt.Errors.Add("invalid scene frame: " + value);
							}
							break;
						case "export": opt.Export = true; break;
						case "export-root":
							opt.Export = true;
							opt.ExportRoot = Path.GetFullPath(value, Program.OriginalFolder);
							break;
						case "export-to":
							opt.Export = true;
							opt.ExportTo = Path.GetFullPath(value, Program.OriginalFolder);
							break;
						case "export-name":
							opt.Export = true;
							opt.ExportName = value;
							break;
						case "export-full": opt.Export = true; opt.ExportFull = true; break;
						case "install": opt.Export = true; opt.ExportInstall = true; break;
						case "overwrite": opt.Export = true; opt.ExportOverwrite = true; break;
						case "no-backup": opt.Export = true; opt.ExportNoBackup = true; break;
						case "discover":
							opt.DiscoverMode = value.ToLowerInvariant() switch {
								"quick" => HdStudioDiscoveryModes.Quick,
								"deep" => HdStudioDiscoveryModes.Deep,
								"replay" => HdStudioDiscoveryModes.Replay,
								"assisted" => HdStudioDiscoveryModes.Assisted,
								_ => ""
							};
							if(opt.DiscoverMode.Length == 0) {
								opt.Errors.Add("invalid discovery mode (quick|deep|replay|assisted): " + value);
								opt.DiscoverMode = null;
							}
							break;
						case "discover-budget":
							if(!int.TryParse(value, out opt.DiscoverFrames) || opt.DiscoverFrames < 300) {
								opt.Errors.Add("invalid discovery budget (>=300): " + value);
							}
							break;
						case "discover-chunk":
							if(!int.TryParse(value, out opt.DiscoverChunk) || opt.DiscoverChunk < 300) {
								opt.Errors.Add("invalid discovery chunk (>=300): " + value);
							}
							break;
						case "discover-seed":
							if(!int.TryParse(value, out opt.DiscoverSeed) || opt.DiscoverSeed <= 0) {
								opt.Errors.Add("invalid discovery seed: " + value);
							}
							break;
						case "discover-saturation":
							if(!int.TryParse(value, out opt.DiscoverSaturation) || opt.DiscoverSaturation < 1) {
								opt.Errors.Add("invalid saturation window (>=1): " + value);
							}
							break;
						case "discover-restart": opt.DiscoverRestart = true; break;
						case "archaeology": opt.Archaeology = true; break;
						case "arch-mode":
							opt.ArchMode = value.ToLowerInvariant() switch {
								"quick" => "quick",
								"deep" => "deep",
								"exhaustive" => "exhaustive",
								_ => ""
							};
							if(opt.ArchMode.Length == 0) {
								opt.Errors.Add("invalid archaeology mode (quick|deep|exhaustive): " + value);
								opt.ArchMode = "deep";
							}
							break;
						case "arch-dynamic": opt.ArchDynamic = true; break;
						case "arch-frames":
							if(!int.TryParse(value, out opt.ArchFrames) || opt.ArchFrames < 300) {
								opt.Errors.Add("invalid archaeology dynamic frame budget (>=300): " + value);
							}
							break;
						case "arch-assets":
							if(!int.TryParse(value, out opt.ArchAssets) || opt.ArchAssets < 0) {
								opt.Errors.Add("invalid archaeology asset limit (0=all, or >0): " + value);
							}
							break;
						case "arch-streams":
							if(!int.TryParse(value, out opt.ArchStreams) || opt.ArchStreams < 0) {
								opt.Errors.Add("invalid archaeology stream cap (>=0): " + value);
							}
							break;
						case "arch-no-structural": opt.ArchNoStructural = true; break;
						case "arch-no-resolve": opt.ArchNoResolve = true; break;
						case "arch-compositions-only": opt.ArchCompositionsOnly = true; break;
						case "arch-gap-seconds":
							if(!int.TryParse(value, out opt.ArchGapSeconds) || opt.ArchGapSeconds < 1) {
								opt.Errors.Add("invalid archaeology gap-resolution seconds (>=1): " + value);
							}
							break;
						case "arch-force": opt.ArchForce = true; break;
						case "arch-selftest": opt.ArchSelfTest = true; break;
						case "arch-batch":
							opt.Archaeology = true;
							opt.ArchBatchRoot = Path.GetFullPath(value, Program.OriginalFolder);
							break;
						case "arch-out-root":
							opt.ArchOutRoot = Path.GetFullPath(value, Program.OriginalFolder);
							break;
						case "arch-parallel":
							if(!int.TryParse(value, out opt.ArchParallel) || opt.ArchParallel < 1) {
								opt.Errors.Add("invalid archaeology parallel worker count (>=1): " + value);
							}
							break;
						case "arch-evidence": opt.ArchEvidence = Path.GetFullPath(value, Program.OriginalFolder); break;
						case "arch-evidence-map": opt.ArchEvidenceMap = Path.GetFullPath(value, Program.OriginalFolder); break;
						case "slice-sheet": opt.SheetSlicePath = Path.GetFullPath(value, Program.OriginalFolder); break;
						case "slice-out": opt.SliceOut = Path.GetFullPath(value, Program.OriginalFolder); break;
						case "grid":
							{
								string[] parts = value.Split('x', 'X');
								if(parts.Length == 2 && int.TryParse(parts[0], out int columns) && int.TryParse(parts[1], out int rows) && columns > 0 && rows > 0) {
									opt.SliceColumns = columns;
									opt.SliceRows = rows;
								} else {
									opt.Errors.Add("invalid grid (COLSxROWS): " + value);
								}
							}
							break;
						case "slice-frame":
							{
								string[] parts = value.Split('x', 'X');
								if(parts.Length == 2 && int.TryParse(parts[0], out int frameWidth) && int.TryParse(parts[1], out int frameHeight) && frameWidth > 0 && frameHeight > 0) {
									opt.SliceFrameWidth = frameWidth;
									opt.SliceFrameHeight = frameHeight;
								} else {
									opt.Errors.Add("invalid frame size (WxH): " + value);
								}
							}
							break;
						case "slice-margin":
							{
								string[] parts = value.Split('x', ',');
								if(parts.Length == 1 && int.TryParse(parts[0], out int margin) && margin >= 0) {
									opt.SliceMarginX = opt.SliceMarginY = margin;
								} else if(parts.Length == 2 && int.TryParse(parts[0], out int mx) && int.TryParse(parts[1], out int my) && mx >= 0 && my >= 0) {
									opt.SliceMarginX = mx;
									opt.SliceMarginY = my;
								} else {
									opt.Errors.Add("invalid margin (N or XxY): " + value);
								}
							}
							break;
						case "slice-spacing":
							{
								string[] parts = value.Split('x', ',');
								if(parts.Length == 1 && int.TryParse(parts[0], out int spacing) && spacing >= 0) {
									opt.SliceSpacingX = opt.SliceSpacingY = spacing;
								} else if(parts.Length == 2 && int.TryParse(parts[0], out int sx) && int.TryParse(parts[1], out int sy) && sx >= 0 && sy >= 0) {
									opt.SliceSpacingX = sx;
									opt.SliceSpacingY = sy;
								} else {
									opt.Errors.Add("invalid spacing (N or XxY): " + value);
								}
							}
							break;
						case "slice-trim": opt.SliceTrim = true; break;
						case "catalog":
							opt.CatalogPath = Path.GetFullPath(value, Program.OriginalFolder);
							break;
						case "demo": opt.Demo = true; break;
						case "spriteid":
							if(!int.TryParse(value, out opt.SpriteId) || opt.SpriteId < 0 || opt.SpriteId > 255) {
								opt.Errors.Add("invalid sprite id (0-255): " + value);
								opt.SpriteId = -1;
							}
							break;
						case "disasm":
							opt.DisasmPath = Path.GetFullPath(value, Program.OriginalFolder);
							break;
						case "shots":
							if(!int.TryParse(value, out opt.Shots) || opt.Shots < 1 || opt.Shots > 20) {
								opt.Errors.Add("invalid screenshot count (1-20): " + value);
							}
							break;
						case "verify-at":
							//Exact-scene verification can replay several captured scenes in one
							//HD/original pass: --verify-at=1210,1400,1800
							foreach(string part in value.Split(new[] { ',', ';', '+' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) {
								if(int.TryParse(part, out int frame) && frame >= 1) {
									opt.VerifyAtFrames.Add(frame);
								} else {
									opt.Errors.Add("invalid exact verification frame (>=1): " + part);
								}
							}
							break;
						case "scale":
							if(uint.TryParse(value, out uint scale) && scale >= 1 && scale <= 10) {
								opt.Scale = scale;
							} else {
								opt.Errors.Add("invalid scale (1-10): " + value);
							}
							break;
						case "filter":
							switch(value.ToLowerInvariant()) {
								case "xbrz": opt.Filter = ScaleFilterType.xBRZ; break;
								case "hqx": opt.Filter = ScaleFilterType.HQX; break;
								case "scale2x": opt.Filter = ScaleFilterType.Scale2x; break;
								case "prescale": case "none": opt.Filter = ScaleFilterType.Prescale; break;
								default: opt.Errors.Add("unknown filter: " + value); break;
							}
							break;
						case "frames":
							if(!int.TryParse(value, out opt.Frames) || opt.Frames <= 0) {
								opt.Errors.Add("invalid frame count: " + value);
							}
							opt.FramesSpecified = true;
							break;
						case "seed":
							if(!int.TryParse(value, out opt.Seed) || opt.Seed <= 0) {
								opt.Errors.Add("invalid seed: " + value);
							}
							break;
						case "timeout":
							if(!int.TryParse(value, out opt.TimeoutSeconds) || opt.TimeoutSeconds <= 0) {
								opt.Errors.Add("invalid timeout: " + value);
							}
							break;
						case "out":
							opt.OutFolder = Path.GetFullPath(value, Program.OriginalFolder);
							break;
						case "project":
							opt.ProjectFolder = Path.GetFullPath(value, Program.OriginalFolder);
							break;
						case "log":
							//Mesen is a windowed program: when the output is redirected (e.g. to a file or a pipe)
							//the console messages are lost, so they are also written to this file
							_logFile = Path.GetFullPath(value, Program.OriginalFolder);
							Directory.CreateDirectory(Path.GetDirectoryName(_logFile)!);
							File.WriteAllText(_logFile, "");
							break;
						default:
							opt.Errors.Add("unknown option: " + arg);
							break;
					}
					continue;
				}

				string path = Path.GetFullPath(arg, Program.OriginalFolder);
				if(!File.Exists(path)) {
					opt.Errors.Add("file not found: " + arg);
					continue;
				}

				switch(Path.GetExtension(path).ToLowerInvariant()) {
					case ".lua": opt.LuaScripts.Add(path); break;
					case ".mmo": case ".bk2": case ".fm2": opt.MoviePath = path; break;
					default: opt.RomPath = path; break;
				}
			}

			if(!IsValidScale(opt.Filter, opt.Scale)) {
				opt.Errors.Add($"scale {opt.Scale}x is not available for the {opt.Filter} filter (xbrz: 2-6, hqx/scale2x: 2-4, prescale: 1-10)");
			}
			return opt;
		}

		private static bool IsValidScale(ScaleFilterType filter, uint scale)
		{
			return filter switch {
				ScaleFilterType.xBRZ => scale >= 2 && scale <= 6,
				ScaleFilterType.HQX or ScaleFilterType.Scale2x => scale >= 2 && scale <= 4,
				_ => scale >= 1 && scale <= 10
			};
		}

		private static string NormalizeSwitch(string arg)
		{
			arg = arg.Trim();
			if(arg.StartsWith("--")) {
				return arg.Substring(2);
			} else if(arg.StartsWith("-") || arg.StartsWith("/")) {
				return arg.Substring(1);
			}
			return arg;
		}

		private static HdStudioArchaeologyOptions BuildArchaeologyOptions(Options opt)
		{
			HdStudioArchaeologyOptions options = HdStudioArchaeologyOptions.ForMode(opt.ArchMode);
			options.IncludeStructural = !opt.ArchNoStructural;
			options.RunDynamicConfirmation = opt.ArchDynamic;
			options.DynamicFrames = opt.ArchFrames;
			options.ResolveGaps = !opt.ArchNoResolve || opt.ArchCompositionsOnly;
			options.CompositionsOnly = opt.ArchCompositionsOnly;
			options.MaxGapResolutionSeconds = opt.ArchGapSeconds > 0 ? opt.ArchGapSeconds : options.MaxGapResolutionSeconds;
			options.Force = opt.ArchForce;
			options.EngineFingerprint = HdStudioEvidenceGraph.ComputeEngineFingerprint();
			options.EvidencePackFolder = opt.ArchEvidence ?? "";
			options.EvidenceMapPath = opt.ArchEvidenceMap ?? "";
			if(opt.ArchBatchRoot != null && opt.ArchAssets < 0) {
				//Batch catalogs are paginated and no longer capped. Assets are written
				//to page files so large inventories remain accessible.
				options.MaxAssets = 0;
				options.MaxCandidateStreams = Math.Min(options.MaxCandidateStreams, 128);
			}
			if(opt.ArchAssets >= 0) {
				options.MaxAssets = opt.ArchAssets;
			}
			if(opt.ArchStreams > 0) {
				options.MaxCandidateStreams = opt.ArchStreams;
			}
			return options;
		}

		private static void PrintUsage()
		{
			Log("");
			Log("Usage: Mesen --hdstudio game.nes [movie.mmo|movie.bk2|movie.fm2] [script.lua] [--scale=4] [--filter=xbrz|hqx|scale2x|prescale] [--frames=18000] [--out=folder] [--timeout=1800] [--log=file.txt] [--generate] [--levels [--sweep]] [--disasm=folder] [--maps] [--playerforms] [--demo] [--reportonly] [--verify [--shots=4] [--verify-at=FRAME]]");
			Log("  --maps with --disasm=FOLDER: full level maps as PNG + exact per-level tile usage (uses the game's own level generator).");
			Log("  --playerforms: SMB3 (USA) only: all eight player suits plus Death and their named poses, exact sprite palettes.");
			Log("  --atlasrender: render the mapper-aware object-atlas CSV captures in HdStudio/sprites (does not run the game).");
			Log("  --assets: export the versioned asset schema to HdStudio/assets/assets.json.");
			Log("  --selftest: run offline geometry, segmentation, mirroring and adaptation checks (no ROM needed).");
			Log("  --compile: rebuild HdStudio/project.hdstudio.json as a standard Mesen pack (--validate checks it without writing).");
			Log("  --export [--export-root=DIR|--export-to=DIR] [--minimal] [--install]: stage, validate and install a distributable pack.");
			Log("  --discover=quick|deep|replay|assisted [--discover-budget=N]: resumable, chunked discovery with a session file.");
			Log("  --archaeology [--arch-mode=quick|deep|exhaustive] [--arch-dynamic [--arch-frames=N]] [--arch-assets=N|0] [--arch-no-resolve] [--arch-compositions-only] [--arch-gap-seconds=N]: static-first RetroArchaeology; writes a paginated HdStudio/archaeology catalog and executes automatic gap resolution.");
			Log("  --arch-selftest: run the synthetic archaeology, graph, catalog and batch fixtures (no ROM needed).");
			Log("  --arch-batch=DIR [--arch-out-root=DIR] [--arch-parallel=N]: run the same RetroArchaeology pipeline over every .nes below DIR.");
			Log("  --arch-evidence=DIR: read existing tiles/capture evidence read-only (single ROM); --arch-evidence-map=FILE: title->pack-folder JSON for batch correlation.");
			Log("  --demo: records a short real-Mesen GIF with the HD pack active (SMB3 1-1).");
		}

		private static void Log(string message)
		{
			Console.WriteLine(message);
			if(_logFile != null) {
				try {
					File.AppendAllText(_logFile, message + Environment.NewLine);
				} catch {
				}
			}
		}

		private static string? _logFile;

		[DllImport("kernel32.dll")]
		private static extern bool AttachConsole(int processId);

		private static void AttachToParentConsole()
		{
			//Mesen is a GUI application: attach to the console that launched it so the progress is visible
			if(OperatingSystem.IsWindows() && AttachConsole(-1)) {
				StreamWriter writer = new(Console.OpenStandardOutput()) { AutoFlush = true };
				Console.SetOut(writer);
				Console.WriteLine();
			}
		}
	}
}
