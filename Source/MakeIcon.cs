using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace StillMouse
{
    internal static class MakeIcon
    {
        static void Main(string[] args)
        {
            int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 };
            byte[][] pngs = new byte[sizes.Length][];
            for (int i = 0; i < sizes.Length; i++)
            {
                using (var image = new Bitmap(sizes[i], sizes[i], PixelFormat.Format32bppArgb))
                using (var g = Graphics.FromImage(image))
                using (var stream = new MemoryStream())
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    Art.Logo(g, 0, 0, sizes[i], true);
                    image.Save(stream, ImageFormat.Png);
                    pngs[i] = stream.ToArray();
                }
            }
            using (var w = new BinaryWriter(File.Create(args[0])))
            {
                w.Write((short)0);
                w.Write((short)1);
                w.Write((short)sizes.Length);
                int offset = 6 + sizes.Length * 16;
                for (int i = 0; i < sizes.Length; i++)
                {
                    w.Write((byte)sizes[i]);
                    w.Write((byte)sizes[i]);
                    w.Write((short)0);
                    w.Write((short)1);
                    w.Write((short)32);
                    w.Write(pngs[i].Length);
                    w.Write(offset);
                    offset += pngs[i].Length;
                }
                foreach (byte[] p in pngs) w.Write(p);
            }
        }
    }
}
