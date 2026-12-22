using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Rubrica
{
    /// <summary>Page preview through PDFium. PDFium is not thread-safe, so every call shares one lock.</summary>
    sealed unsafe class PdfView : IDisposable
    {
        [DllImport("pdfium")] static extern void FPDF_InitLibrary();
        [DllImport("pdfium")] static extern IntPtr FPDF_LoadMemDocument(IntPtr data, int size, IntPtr password);
        [DllImport("pdfium")] static extern void FPDF_CloseDocument(IntPtr doc);
        [DllImport("pdfium")] static extern int FPDF_GetPageCount(IntPtr doc);
        [DllImport("pdfium")] static extern IntPtr FPDF_LoadPage(IntPtr doc, int index);
        [DllImport("pdfium")] static extern void FPDF_ClosePage(IntPtr page);
        [DllImport("pdfium")] static extern float FPDF_GetPageWidthF(IntPtr page);
        [DllImport("pdfium")] static extern float FPDF_GetPageHeightF(IntPtr page);
        [DllImport("pdfium")] static extern IntPtr FPDFBitmap_CreateEx(int w, int h, int format, IntPtr scan0, int stride);
        [DllImport("pdfium")] static extern void FPDFBitmap_Destroy(IntPtr bitmap);
        [DllImport("pdfium")] static extern void FPDF_RenderPageBitmap(IntPtr bitmap, IntPtr page, int x, int y, int w, int h, int rotate, int flags);
        [DllImport("pdfium")] static extern IntPtr FPDFDOC_InitFormFillEnvironment(IntPtr doc, byte* info);
        [DllImport("pdfium")] static extern void FPDFDOC_ExitFormFillEnvironment(IntPtr form);
        [DllImport("pdfium")] static extern void FPDF_FFLDraw(IntPtr form, IntPtr bitmap, IntPtr page, int x, int y, int w, int h, int rotate, int flags);
        const int Bgra = 4, WithAnnotations = 1;

        static readonly object gate = new object();
        static bool ready;

        GCHandle data;
        IntPtr doc, form;
        readonly byte* info; // PDFium keeps this pointer while the form exists
        public int PageCount { get; }

        public PdfView(byte[] pdf)
        {
            lock (gate)
            {
                if (!ready) { FPDF_InitLibrary(); ready = true; }
                data = GCHandle.Alloc(pdf, GCHandleType.Pinned);
                doc = FPDF_LoadMemDocument(data.AddrOfPinnedObject(), pdf.Length, IntPtr.Zero);
                if (doc == IntPtr.Zero) { data.Free(); throw new SignException(L.T("El archivo no es un PDF válido o está dañado.", "The file is not a valid PDF or is damaged.")); }
                PageCount = FPDF_GetPageCount(doc);
                // Form fields, earlier signatures among them, are drawn by the form module. No callbacks: version 1, no scripts.
                info = (byte*)NativeMemory.AllocZeroed(1024);
                *(int*)info = 1;
                form = FPDFDOC_InitFormFillEnvironment(doc, info);
            }
        }

        public Size PageSize(int index)
        {
            lock (gate)
            {
                var page = Open(index);
                try { return new Size(FPDF_GetPageWidthF(page), FPDF_GetPageHeightF(page)); }
                finally { FPDF_ClosePage(page); }
            }
        }

        public Bitmap Render(int index, int w, int h)
        {
            var image = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            using (var buffer = image.Lock())
                lock (gate)
                {
                    new Span<byte>((void*)buffer.Address, buffer.RowBytes * h).Fill(255);
                    var page = Open(index);
                    var target = FPDFBitmap_CreateEx(w, h, Bgra, buffer.Address, buffer.RowBytes);
                    try
                    {
                        FPDF_RenderPageBitmap(target, page, 0, 0, w, h, 0, WithAnnotations);
                        if (form != IntPtr.Zero) FPDF_FFLDraw(form, target, page, 0, 0, w, h, 0, WithAnnotations);
                    }
                    finally { FPDFBitmap_Destroy(target); FPDF_ClosePage(page); }
                }
            return image;
        }

        IntPtr Open(int index)
        {
            if (doc == IntPtr.Zero) throw new ObjectDisposedException(nameof(PdfView));
            var page = FPDF_LoadPage(doc, index);
            return page != IntPtr.Zero ? page : throw new SignException(L.T("La página está dañada.", "The page is damaged."));
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (doc == IntPtr.Zero) return;
                if (form != IntPtr.Zero) FPDFDOC_ExitFormFillEnvironment(form);
                FPDF_CloseDocument(doc);
                doc = form = IntPtr.Zero;
                NativeMemory.Free(info);
                data.Free();
            }
        }
    }
}
