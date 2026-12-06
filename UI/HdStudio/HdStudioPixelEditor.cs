using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Mesen.HdStudio
{
	/// <summary>
	/// Paints an HD replacement by hand, at the exact output size of the original object,
	/// with the untouched original beside it. Save writes a PNG; the ROM is never touched.
	/// </summary>
	internal sealed class HdStudioPixelEditor : Window
	{
		private readonly int _width, _height, _zoom;
		private readonly uint[] _pixels; //BGRA, not premultiplied
		private readonly Stack<uint[]> _undo = new();
		private readonly Image _canvas = new() { Stretch = Stretch.Fill };
		private readonly TextBox _color = new() { Width = 100, Text = "#FFFFFF" };
		private readonly CheckBox _eraser = new() { Content = "Eraser" };

		/// <param name="startPath">Image to start from (the current replacement or the original).</param>
		/// <param name="originalPath">Untouched original, shown on the left.</param>
		public HdStudioPixelEditor(string title, string startPath, string originalPath, int width, int height, string savePath)
		{
			_width = width;
			_height = height;
			_zoom = Math.Max(1, Math.Min(640 / width, 640 / height));
			_pixels = Load(startPath, width, height);
			uint[] original = Load(originalPath, width, height);

			Title = "Edit pixels - " + title;
			SizeToContent = SizeToContent.WidthAndHeight;
			WindowStartupLocation = WindowStartupLocation.CenterOwner;

			Image before = new() { Source = ToBitmap(original), Width = width * _zoom, Height = height * _zoom, Stretch = Stretch.Fill };
			RenderOptions.SetBitmapInterpolationMode(before, BitmapInterpolationMode.None);
			RenderOptions.SetBitmapInterpolationMode(_canvas, BitmapInterpolationMode.None);
			_canvas.Width = width * _zoom;
			_canvas.Height = height * _zoom;
			Refresh();

			Border paintArea = new() { Background = new SolidColorBrush(Color.Parse("#3A3F47")), Child = _canvas };
			paintArea.PointerPressed += (_, e) => {
				_undo.Push((uint[])_pixels.Clone());
				Paint(e.GetPosition(_canvas));
			};
			paintArea.PointerMoved += (_, e) => {
				if(e.GetCurrentPoint(_canvas).Properties.IsLeftButtonPressed) Paint(e.GetPosition(_canvas));
			};

			//Swatches: the colours already present in the original and the starting image
			WrapPanel swatches = new() { MaxWidth = 400 };
			foreach(uint pixel in original.Concat(_pixels).Where(p => (p >> 24) == 255).Distinct().Take(24)) {
				string hex = "#" + (pixel & 0xFFFFFF).ToString("X6");
				Button swatch = new() { Width = 22, Height = 22, Margin = new Thickness(1), Background = new SolidColorBrush(Color.Parse(hex)) };
				ToolTip.SetTip(swatch, hex);
				swatch.Click += (_, _) => { _color.Text = hex; _eraser.IsChecked = false; };
				swatches.Children.Add(swatch);
			}

			Button undo = new() { Content = "Undo" };
			undo.Click += (_, _) => {
				if(_undo.TryPop(out uint[]? previous)) {
					previous.CopyTo(_pixels, 0);
					Refresh();
				}
			};
			Button save = new() { Content = "Use this artwork" };
			save.Click += (_, _) => {
				System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(savePath)!);
				using WriteableBitmap bitmap = ToBitmap(_pixels);
				bitmap.Save(savePath, PngBitmapEncoderOptions.Default);
				Close(true);
			};
			Button cancel = new() { Content = "Cancel" };
			cancel.Click += (_, _) => Close(false);

			StackPanel tools = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
			tools.Children.AddRange(new Control[] { new TextBlock() { Text = "Colour", VerticalAlignment = VerticalAlignment.Center }, _color, _eraser, undo, save, cancel });

			StackPanel views = new() { Orientation = Orientation.Horizontal, Spacing = 16 };
			views.Children.Add(Labelled("Before", new Border() { Background = paintArea.Background, Child = before }));
			views.Children.Add(Labelled("After (paint here)", paintArea));

			StackPanel root = new() { Margin = new Thickness(12), Spacing = 8 };
			root.Children.AddRange(new Control[] { tools, swatches, views });
			Content = root;
		}

		private static Control Labelled(string label, Control content)
		{
			StackPanel panel = new() { Spacing = 4 };
			panel.Children.Add(new TextBlock() { Text = label });
			panel.Children.Add(content);
			return panel;
		}

		private void Paint(Point point)
		{
			int x = (int)(point.X / _zoom), y = (int)(point.Y / _zoom);
			if(x < 0 || y < 0 || x >= _width || y >= _height) return;
			uint value = 0;
			if(_eraser.IsChecked != true) {
				if(!Color.TryParse(_color.Text ?? "", out Color color)) return;
				value = color.ToUInt32();
			}
			_pixels[y * _width + x] = value;
			Refresh();
		}

		private void Refresh() => _canvas.Source = ToBitmap(_pixels);

		private WriteableBitmap ToBitmap(uint[] pixels)
		{
			WriteableBitmap bitmap = new(new PixelSize(_width, _height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
			using(ILockedFramebuffer buffer = bitmap.Lock()) {
				for(int y = 0; y < _height; y++) {
					Marshal.Copy((int[])(object)pixels, y * _width, buffer.Address + y * buffer.RowBytes, _width);
				}
			}
			return bitmap;
		}

		//Loads any image, resampled with hard pixel edges to the object's output size.
		private static uint[] Load(string path, int width, int height)
		{
			using SkiaSharp.SKBitmap source = SkiaSharp.SKBitmap.Decode(path) ?? throw new InvalidOperationException("Cannot read " + path);
			uint[] pixels = new uint[width * height];
			for(int y = 0; y < height; y++) {
				for(int x = 0; x < width; x++) {
					SkiaSharp.SKColor c = source.GetPixel(x * source.Width / width, y * source.Height / height);
					pixels[y * width + x] = c.Alpha == 0 ? 0 : (uint)((c.Alpha << 24) | (c.Red << 16) | (c.Green << 8) | c.Blue);
				}
			}
			return pixels;
		}
	}
}
