using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace MediaForgeTools
{
    internal static class IconGen
    {
        private static int Main(string[] args)
        {
            if (args == null || args.Length < 1)
            {
                Console.Error.WriteLine("Usage: IconGen.exe <out.ico>");
                return 1;
            }
            string outPath = args[0];
            string dir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            int[] sizes = new int[] { 16, 32, 48, 256 };
            List<byte[]> pngFrames = new List<byte[]>();
            for (int i = 0; i < sizes.Length; i++)
            {
                pngFrames.Add(RenderIconPng(sizes[i]));
            }

            WriteIcoFile(outPath, sizes, pngFrames);

            if (args.Length >= 2 && !string.IsNullOrWhiteSpace(args[1]))
            {
                string pngOut = args[1];
                string pngDir = Path.GetDirectoryName(pngOut);
                if (!string.IsNullOrEmpty(pngDir) && !Directory.Exists(pngDir))
                {
                    Directory.CreateDirectory(pngDir);
                }
                File.WriteAllBytes(pngOut, pngFrames[pngFrames.Count - 1]);
            }
            return 0;
        }

        private static byte[] RenderIconPng(int size)
        {
            using (Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);

                float pad = Math.Max(1f, size * 0.055f);
                float w = size - pad * 2f;
                float r = Math.Max(3f, w * 0.24f);

                using (GraphicsPath bgPath = CreateRoundedRect(pad, pad, w, w, r))
                using (LinearGradientBrush bgBrush = new LinearGradientBrush(
                    new PointF(0, 0),
                    new PointF(size, size),
                    Color.FromArgb(255, 22, 32, 54),
                    Color.FromArgb(255, 11, 15, 23)))
                using (Pen borderPen = new Pen(Color.FromArgb(255, 51, 70, 108), Math.Max(1f, size * 0.032f)))
                {
                    g.FillPath(bgBrush, bgPath);
                    g.DrawPath(borderPen, bgPath);
                }

                // Back photo card (emerald-accented)
                float cardW = size * 0.44f;
                float cardH = size * 0.36f;
                float photoX = size * 0.16f;
                float photoY = size * 0.20f;
                float cardR = Math.Max(2f, size * 0.06f);
                using (GraphicsPath pCard = CreateRoundedRect(photoX, photoY, cardW, cardH, cardR))
                using (LinearGradientBrush pBrush = new LinearGradientBrush(
                    new PointF(photoX, photoY),
                    new PointF(photoX + cardW, photoY + cardH),
                    Color.FromArgb(255, 16, 185, 129),
                    Color.FromArgb(255, 5, 150, 105)))
                {
                    g.FillPath(pBrush, pCard);
                }

                // Mountain glyph on photo card
                if (size >= 32)
                {
                    PointF[] mtn = new PointF[]
                    {
                        new PointF(photoX + cardW * 0.14f, photoY + cardH * 0.80f),
                        new PointF(photoX + cardW * 0.42f, photoY + cardH * 0.42f),
                        new PointF(photoX + cardW * 0.64f, photoY + cardH * 0.68f),
                        new PointF(photoX + cardW * 0.78f, photoY + cardH * 0.52f),
                        new PointF(photoX + cardW * 0.90f, photoY + cardH * 0.80f)
                    };
                    using (SolidBrush wb = new SolidBrush(Color.FromArgb(230, 248, 250, 252)))
                    {
                        g.FillPolygon(wb, mtn);
                    }
                }

                // Front video/compress card (electric blue)
                float vidX = size * 0.40f;
                float vidY = size * 0.44f;
                using (GraphicsPath vCard = CreateRoundedRect(vidX, vidY, cardW, cardH, cardR))
                using (LinearGradientBrush vBrush = new LinearGradientBrush(
                    new PointF(vidX, vidY),
                    new PointF(vidX + cardW, vidY + cardH),
                    Color.FromArgb(255, 59, 130, 246),
                    Color.FromArgb(255, 37, 99, 235)))
                using (Pen vBorder = new Pen(Color.FromArgb(255, 11, 15, 23), Math.Max(1f, size * 0.03f)))
                {
                    g.FillPath(vBrush, vCard);
                    g.DrawPath(vBorder, vCard);
                }

                // Play triangle on video card
                PointF[] tri = new PointF[]
                {
                    new PointF(vidX + cardW * 0.38f, vidY + cardH * 0.26f),
                    new PointF(vidX + cardW * 0.38f, vidY + cardH * 0.74f),
                    new PointF(vidX + cardW * 0.74f, vidY + cardH * 0.50f)
                };
                using (SolidBrush triBrush = new SolidBrush(Color.FromArgb(245, 248, 250, 252)))
                {
                    g.FillPolygon(triBrush, tri);
                }

                // Compression arrows accent top-right
                if (size >= 32)
                {
                    float ax = size * 0.74f;
                    float ay = size * 0.26f;
                    float ar = size * 0.085f;
                    using (Pen ap = new Pen(Color.FromArgb(220, 148, 163, 184), Math.Max(1.4f, size * 0.032f)))
                    {
                        ap.StartCap = LineCap.Round;
                        ap.EndCap = LineCap.Round;
                        g.DrawLine(ap, ax - ar, ay - ar, ax + ar, ay + ar);
                        g.DrawLine(ap, ax + ar, ay - ar, ax + ar, ay + ar);
                        g.DrawLine(ap, ax - ar, ay + ar, ax + ar, ay + ar);
                    }
                }

                using (MemoryStream ms = new MemoryStream())
                {
                    bmp.Save(ms, ImageFormat.Png);
                    return ms.ToArray();
                }
            }
        }

        private static GraphicsPath CreateRoundedRect(float x, float y, float w, float h, float r)
        {
            GraphicsPath path = new GraphicsPath();
            float d = r * 2f;
            path.AddArc(x, y, d, d, 180, 90);
            path.AddArc(x + w - d, y, d, d, 270, 90);
            path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            path.AddArc(x, y + h - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private static void WriteIcoFile(string path, int[] sizes, List<byte[]> pngFrames)
        {
            using (FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
            using (BinaryWriter bw = new BinaryWriter(fs))
            {
                // ICONDIR header
                bw.Write((ushort)0);
                bw.Write((ushort)1);
                bw.Write((ushort)sizes.Length);

                int offset = 6 + (16 * sizes.Length);
                for (int i = 0; i < sizes.Length; i++)
                {
                    byte dim = sizes[i] >= 256 ? (byte)0 : (byte)sizes[i];
                    bw.Write(dim);
                    bw.Write(dim);
                    bw.Write((byte)0);
                    bw.Write((byte)0);
                    bw.Write((ushort)1);
                    bw.Write((ushort)32);
                    bw.Write((uint)pngFrames[i].Length);
                    bw.Write((uint)offset);
                    offset += pngFrames[i].Length;
                }

                for (int i = 0; i < pngFrames.Count; i++)
                {
                    bw.Write(pngFrames[i]);
                }
            }
        }
    }
}
