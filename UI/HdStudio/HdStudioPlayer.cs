using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Mesen.Config;
using Mesen.Controls;
using Mesen.Interop;
using Mesen.Utilities;

namespace Mesen.HdStudio
{
	/// <summary>
	/// The Studio's own Mesen core, drawn inside the Studio window.
	///
	/// The Studio is a separate process, so this core is independent of any running
	/// emulator window. The software renderer is used so the picture is an ordinary
	/// Avalonia control that can sit inside a page.
	/// </summary>
	internal sealed class HdStudioPlayer : IDisposable
	{
		private readonly SoftwareRendererView _view;
		private NotificationListener? _listener;
		private bool _initialized;

		public string RomPath { get; private set; } = "";
		public bool HdPackActive { get; private set; }

		public HdStudioPlayer(SoftwareRendererView view)
		{
			_view = view;
			_view.DataContext = new SoftwareRendererViewModel();
		}

		public bool IsLoaded => _initialized && EmuApi.IsRunning();
		public bool IsPaused => IsLoaded && EmuApi.IsPaused();

		private void Initialize(IntPtr windowHandle)
		{
			if(_initialized) return;
			EmuApi.InitDll();
			//The core only sets up video and input when both handles are non-null. The software
			//renderer never draws into the second one, so the window handle serves for both.
			EmuApi.InitializeEmu(ConfigManager.HomeFolder, windowHandle, windowHandle, true, false, false, false);
			ConfigManager.Config.InitializeDefaults();
			ConfigManager.Config.UpgradeConfig();
			ConfigManager.Config.ApplyConfig();
			_listener = new NotificationListener();
			_listener.OnNotification += OnNotification;
			_initialized = true;
		}

		private void OnNotification(NotificationEventArgs e)
		{
			if(e.NotificationType == ConsoleNotificationType.RefreshSoftwareRenderer) {
				_view.UpdateSoftwareRenderer(Marshal.PtrToStructure<SoftwareRendererFrame>(e.Parameter));
			}
		}

		/// <summary>Starts (or restarts) a game, with or without its installed HD pack.</summary>
		public async Task<bool> LoadAsync(IntPtr windowHandle, string romPath, bool hdPack)
		{
			Initialize(windowHandle);
			ConfigManager.Config.Nes.EnableHdPacks = hdPack;
			ConfigManager.Config.Nes.ApplyConfig();
			bool loaded = await Task.Run(() => EmuApi.LoadRom(romPath));
			if(loaded) {
				RomPath = romPath;
				HdPackActive = hdPack;
				EmuApi.Resume();
			}
			return loaded;
		}

		public void TogglePause()
		{
			if(!IsLoaded) return;
			if(EmuApi.IsPaused()) EmuApi.Resume(); else EmuApi.Pause();
		}

		public void Stop()
		{
			if(!_initialized) return;
			EmuApi.Stop();
			RomPath = "";
		}

		public void Dispose()
		{
			if(!_initialized) return;
			_initialized = false;
			_listener?.Dispose();
			EmuApi.Stop();
			EmuApi.Release();
		}
	}
}
