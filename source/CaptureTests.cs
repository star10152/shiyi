namespace Shiyi;

internal static class CaptureTests
{
    public static void Register(Action<string, Action> test)
    {
        void Check(bool value) { if (!value) throw new InvalidOperationException("截图标注检查失败"); }
        Bitmap Background() { var bitmap = new Bitmap(400, 300); using var graphics = Graphics.FromImage(bitmap); graphics.Clear(Color.White); return bitmap; }
        var selection = new Rectangle(80, 40, 200, 150);
        test("矩形标注支持反向拖动并正确映射到截图", () =>
        {
            using var source = Background(); var mark = new CaptureMark(CaptureTool.Rectangle, Color.Red, 4, new Point(200, 120)); mark.Update(new Point(100, 60));
            using var output = ScreenCapture.Render(source, selection, new[] { mark });
            var pixel = output.GetPixel(20, 50); Check(output.Size == selection.Size && pixel.R > 230 && pixel.G < 50 && output.GetPixel(60, 50).ToArgb() == Color.White.ToArgb());
        });
        test("椭圆圈选保留内部原图", () =>
        {
            using var source = Background(); var mark = new CaptureMark(CaptureTool.Ellipse, Color.Blue, 4, new Point(110, 70)); mark.Update(new Point(230, 150));
            using var output = ScreenCapture.Render(source, selection, new[] { mark });
            var pixel = output.GetPixel(90, 30); Check(pixel.B > 220 && pixel.R < 50 && output.GetPixel(90, 70).ToArgb() == Color.White.ToArgb());
        });
        test("画笔折线正确合成且不改动原始屏幕图", () =>
        {
            using var source = Background(); var mark = new CaptureMark(CaptureTool.Pen, Color.Lime, 4, new Point(90, 100)); mark.Update(new Point(150, 100)); mark.Update(new Point(150, 150));
            using var output = ScreenCapture.Render(source, selection, new[] { mark });
            var pixel = output.GetPixel(40, 60); Check(pixel.G > 220 && pixel.R < 50 && source.GetPixel(120, 100).ToArgb() == Color.White.ToArgb());
        });
        test("截图仅包含选区原图和标注，不包含边框与工具栏", () =>
        {
            using var source = Background(); source.SetPixel(selection.X, selection.Y, Color.DarkMagenta);
            using var plain = ScreenCapture.Render(source, selection, Array.Empty<CaptureMark>());
            Check(plain.Size == selection.Size && plain.GetPixel(0, 0).ToArgb() == Color.DarkMagenta.ToArgb());
            var mark = new CaptureMark(CaptureTool.Pen, Color.Red, 4, new Point(0, 50)); mark.Update(new Point(399, 50));
            using var clipped = ScreenCapture.Render(source, selection, new[] { mark });
            Check(clipped.Size == selection.Size && clipped.GetPixel(0, 10).R > 230 && clipped.GetPixel(0, 10).G < 50);
        });
        test("工具栏优先在选区下方，底部空间不足时移至上方", () =>
        {
            var area = new Rectangle(0, 0, 800, 600); var size = new Size(620, 58);
            var below = ScreenCapture.PlaceToolbar(new Rectangle(100, 100, 240, 80), size, area, 8);
            var above = ScreenCapture.PlaceToolbar(new Rectangle(100, 500, 240, 80), size, area, 8);
            Check(area.Contains(below) && below.Top == 188 && area.Contains(above) && above.Bottom == 492);
        });
        test("窄屏和负坐标显示器的工具栏不越界", () =>
        {
            var area = new Rectangle(-900, -300, 900, 600);
            var toolbar = ScreenCapture.PlaceToolbar(new Rectangle(-200, 200, 150, 90), new Size(1200, 100), area, 8);
            Check(area.Contains(toolbar) && toolbar.Width <= area.Width - 16);
        });
        test("框选增大、缩小和反向移动的局部刷新与完整绘制逐像素一致", () =>
        {
            using var source = Background(); using var preview = new CapturePreview(source, 96);
            using var partial = new Bitmap(source.Width, source.Height); using var full = new Bitmap(source.Width, source.Height);
            using var graphics = Graphics.FromImage(partial); using var expected = Graphics.FromImage(full);
            var bounds = new Rectangle(Point.Empty, source.Size); var hint = new Rectangle(20, 10, 360, 45);
            var none = Array.Empty<CaptureMark>(); Rectangle before = Rectangle.Empty;
            preview.Draw(graphics, bounds, before, hint, none, null);
            foreach (var after in new[] { new Rectangle(90, 90, 80, 60), new Rectangle(90, 90, 230, 170),
                new Rectangle(90, 90, 110, 50), new Rectangle(0, 0, 95, 95), new Rectangle(0, 0, 320, 260),
                new Rectangle(150, 40, 1, 210), new Rectangle(240, 200, 150, 90), Rectangle.Empty })
            {
                using var damage = preview.Changes(before, after);
                graphics.SetClip(damage, System.Drawing.Drawing2D.CombineMode.Replace);
                preview.Draw(graphics, Rectangle.Ceiling(damage.GetBounds(graphics)), after, hint, none, null);
                preview.Draw(expected, bounds, after, hint, none, null);
                Check(Pixels(partial).SequenceEqual(Pixels(full))); before = after;
            }
        });
        test("画笔局部刷新、撤销及提示条消失不残留标注或拖影", () =>
        {
            using var source = Background(); using var preview = new CapturePreview(source, 96);
            using var partial = new Bitmap(source.Width, source.Height); using var full = new Bitmap(source.Width, source.Height);
            using var graphics = Graphics.FromImage(partial); using var expected = Graphics.FromImage(full);
            var bounds = new Rectangle(Point.Empty, source.Size); var hint = new Rectangle(20, 10, 360, 45);
            var rect = new Rectangle(40, 40, 300, 230); var marks = new List<CaptureMark>();
            preview.Draw(graphics, bounds, rect, hint, marks, null);
            var hintDamage = Rectangle.Inflate(hint, 2, 2);
            using (var damage = new Region(hintDamage))
            {
                graphics.SetClip(damage, System.Drawing.Drawing2D.CombineMode.Replace); preview.Draw(graphics, hintDamage, rect, Rectangle.Empty, marks, null);
            }
            var mark = new CaptureMark(CaptureTool.Pen, Color.Red, 4, new Point(60, 120));
            foreach (var point in new[] { new Point(100, 110), new Point(210, 200), new Point(290, 130) })
            {
                mark.Update(point); graphics.SetClip(mark.Bounds);
                preview.Draw(graphics, mark.Bounds, rect, Rectangle.Empty, marks, mark);
                preview.Draw(expected, bounds, rect, Rectangle.Empty, marks, mark);
                Check(Pixels(partial).SequenceEqual(Pixels(full)));
            }
            graphics.SetClip(mark.Bounds); preview.Draw(graphics, mark.Bounds, rect, Rectangle.Empty, marks, null);
            preview.Draw(expected, bounds, rect, Rectangle.Empty, marks, null);
            Check(Pixels(partial).SequenceEqual(Pixels(full)));
            using var unchanged = preview.Changes(rect, rect); Check(unchanged.IsEmpty(graphics));
        });
        test("截图缓存保持选区原色、遮罩颜色且不修改原图", () =>
        {
            using var source = Background(); source.SetPixel(100, 100, Color.Magenta);
            using var preview = new CapturePreview(source, 96); using var output = new Bitmap(400, 300); using var graphics = Graphics.FromImage(output);
            preview.Draw(graphics, new Rectangle(0, 0, 400, 300), new Rectangle(80, 80, 100, 100), Rectangle.Empty, Array.Empty<CaptureMark>(), null);
            Check(output.GetPixel(100, 100).ToArgb() == Color.Magenta.ToArgb() && source.GetPixel(100, 100).ToArgb() == Color.Magenta.ToArgb());
            var outside = output.GetPixel(10, 200); Check(outside.R is > 125 and < 140 && outside.G is > 125 and < 140);
        });
        test("窗口推荐按遮挡顺序选择鼠标下最上层窗口", () =>
        {
            var front = new Rectangle(150, 100, 250, 200); var back = new Rectangle(50, 50, 600, 400);
            var picker = new CaptureWindows(new[] { front, back }, new[] { new Rectangle(0, 0, 800, 600) }, new Rectangle(0, 0, 800, 600));
            Check(picker.At(new Point(200, 150)) == front && picker.At(new Point(100, 100)) == back);
        });
        test("负坐标显示器和部分移出屏幕的窗口推荐裁切准确", () =>
        {
            var monitor = new Rectangle(-900, -300, 900, 600); var window = new Rectangle(-1000, -400, 400, 350);
            var picker = new CaptureWindows(new[] { window }, new[] { monitor }, monitor);
            Check(picker.At(new Point(20, 20)) == new Rectangle(0, 0, 300, 250));
            Check(picker.At(new Point(600, 500)) == new Rectangle(0, 0, 900, 600));
        });
        test("桌面推荐当前显示器，显示器间空隙不产生虚假窗口", () =>
        {
            var picker = new CaptureWindows(Array.Empty<Rectangle>(), new[] { new Rectangle(-900, 0, 900, 600), new Rectangle(0, -300, 800, 600) }, new Rectangle(-900, -300, 1700, 900));
            Check(picker.At(new Point(100, 500)) == new Rectangle(0, 300, 900, 600));
            Check(picker.At(new Point(1000, 100)) == new Rectangle(900, 0, 800, 600));
            Check(picker.At(new Point(100, 100)).IsEmpty);
        });
        test("单击容忍轻微手抖，拖动越过阈值即采用自定义选区", () =>
        {
            var start = new Point(200, 200); var threshold = new Size(4, 4);
            Check(!CaptureWindows.IsDrag(start, new Point(202, 203), threshold));
            Check(CaptureWindows.IsDrag(start, new Point(204, 200), threshold) && CaptureWindows.IsDrag(start, new Point(200, 196), threshold));
            Check(ScreenCapture.Selection(start, new Point(80, 90), new Size(800, 600)) == new Rectangle(80, 90, 120, 110));
        });
        test("箭头标注支持水平/斜向绘制且局部刷新不裁切箭头头部", () =>
        {
            var mark = new CaptureMark(CaptureTool.Arrow, Color.Red, 4, new Point(60, 100));
            mark.Update(new Point(180, 100));
            Check(mark.HasContent);
            using var source = Background(); using var result = ScreenCapture.Render(source, new Rectangle(40, 60, 180, 80), new[] { mark });
            Check(result.GetPixel(60, 40).R > 200 && result.GetPixel(136, 40).R > 200 && result.GetPixel(130, 35).R > 200);
            Check(SpeechPlayback.MatchesSapiLanguage("en", "409", "Microsoft Zira Desktop - English (United States)"));
        });

        test("马赛克以约 11px 色块打码，局部刷新和撤销逐像素一致", () =>
        {
            using var source = Background();
            var rect = new Rectangle(55, 66, 220, 132);
            for (int y = rect.Top; y < rect.Bottom; y++)
                for (int x = rect.Left; x < rect.Right; x++)
                    source.SetPixel(x, y, Color.FromArgb((x + y) % 256, x % 256, y % 256));
            var pixelsBefore = Pixels(source);
            var mark = new CaptureMark(CaptureTool.Mosaic, Color.Red, 3, new Point(143, 143));
            mark.Update(new Point(66, 77));
            using var annotated = ScreenCapture.Render(source, rect, new[] { mark });
            using var original = ScreenCapture.Crop(source, rect);
            Check(annotated.GetPixel(11, 16) == annotated.GetPixel(16, 16));
            Check(annotated.GetPixel(16, 16) == annotated.GetPixel(20, 20));
            Check(annotated.GetPixel(16, 16) != annotated.GetPixel(27, 16));
            Check(annotated.GetPixel(20, 20) != original.GetPixel(20, 20));
            Check(annotated.GetPixel(10, 20) == original.GetPixel(10, 20));
            Check(Pixels(source).SequenceEqual(pixelsBefore));

            using var preview = new CapturePreview(source, 96);
            using var partial = new Bitmap(source.Width, source.Height);
            using var full = new Bitmap(source.Width, source.Height);
            using var paint = Graphics.FromImage(partial);
            using var expected = Graphics.FromImage(full);
            var bounds = new Rectangle(Point.Empty, source.Size);
            var marks = new List<CaptureMark> { mark };
            preview.Draw(paint, bounds, rect, Rectangle.Empty, marks, null);
            Check(partial.GetPixel(rect.X + 20, rect.Y + 20) == annotated.GetPixel(20, 20));
            marks.RemoveAt(0);
            paint.SetClip(mark.Bounds);
            preview.Draw(paint, mark.Bounds, rect, Rectangle.Empty, marks, null);
            preview.Draw(expected, bounds, rect, Rectangle.Empty, marks, null);
            Check(Pixels(partial).SequenceEqual(Pixels(full)));
            using var undone = ScreenCapture.Render(source, rect, marks);
            Check(Pixels(undone).SequenceEqual(Pixels(original)));
        });
        test("中英文多行抗锯齿文字与序号徽章合成、逐步撤销及序号回退", () =>
        {
            using var source = Background();
            var marks = new List<CaptureMark>
            {
                CaptureMark.Text(Color.Blue, 18, new Rectangle(100, 55, 120, 80), "中文\nEnglish")
            };
            marks.Add(CaptureMark.Step(Color.Red, 16, new Point(240, 75), CaptureMark.NextStep(marks), selection));
            marks.Add(CaptureMark.Step(Color.Red, 16, new Point(240, 130), CaptureMark.NextStep(marks), selection));
            Check(marks[1].StepNumber == 1 && marks[2].StepNumber == 2 && CaptureMark.NextStep(marks) == 3);
            using var output = ScreenCapture.Render(source, selection, marks);
            bool FirstLine(int y) => Enumerable.Range(22, 110).Any(x => output.GetPixel(x, y).ToArgb() == Color.Blue.ToArgb());
            Check(Enumerable.Range(15, 22).Any(FirstLine) && Enumerable.Range(37, 24).Any(FirstLine));
            Check(Enumerable.Range(15, 44).Any(y => Enumerable.Range(22, 110).Any(x => output.GetPixel(x, y).R is > 0 and < 255)));
            Check(output.GetPixel(151, 35).ToArgb() == Color.Red.ToArgb());
            Check(Enumerable.Range(86, 9).Any(y => Enumerable.Range(156, 9).Any(x => output.GetPixel(x, y).G > 225)));
            marks.RemoveAt(2);
            using var oneStep = ScreenCapture.Render(source, selection, marks);
            Check(oneStep.GetPixel(151, 90).ToArgb() == Color.White.ToArgb() && CaptureMark.NextStep(marks) == 2);
            marks.RemoveAt(1);
            Check(CaptureMark.NextStep(marks) == 1);
            marks.RemoveAt(0);
            using var undone = ScreenCapture.Render(source, selection, marks);
            using var original = ScreenCapture.Crop(source, selection);
            Check(Pixels(undone).SequenceEqual(Pixels(original)));
        });
        test("PNG 保存保留尺寸与标注像素", () =>
        {
            using var source = Background();
            var mark = CaptureMark.Step(Color.Blue, 16, new Point(130, 90), 1, selection);
            using var image = ScreenCapture.Render(source, selection, new[] { mark });
            string path = Path.Combine(Path.GetTempPath(), $"shiyi-png-{Guid.NewGuid():N}.png");
            try
            {
                CaptureImageFile.WritePng(path, image);
                using var saved = new Bitmap(path);
                Check(saved.RawFormat.Equals(System.Drawing.Imaging.ImageFormat.Png));
                Check(saved.Size == image.Size && Pixels(saved).SequenceEqual(Pixels(image)));
            }
            finally { File.Delete(path); }
        });
        test("贴图按原始屏幕像素定位，支持负坐标与等比尺寸", () =>
        {
            var size = new Size(320, 180);
            var origin = new Point(-710, -53);
            Check(PinnedImageForm.BoundsAt(size, origin, 1) == new Rectangle(-711, -54, 322, 182));
            Check(PinnedImageForm.BoundsAt(size, origin, 0.25).Size == new Size(82, 47));
            Check(PinnedImageForm.BoundsAt(size, origin, 4).Size == new Size(1282, 722));
        });
    }
    static byte[] Pixels(Bitmap bitmap)
    {
        var data = bitmap.LockBits(new Rectangle(Point.Empty, bitmap.Size), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            var bytes = new byte[Math.Abs(data.Stride) * data.Height];
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0, bytes, 0, bytes.Length); return bytes;
        }
        finally { bitmap.UnlockBits(data); }
    }
}
