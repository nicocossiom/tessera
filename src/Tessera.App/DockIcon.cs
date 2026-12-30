using System.Runtime.InteropServices;

namespace Tessera.App;

// Cocoa uses one application-wide Dock image independently of window icons.
internal static class DockIcon
{
    const string ObjC = "/usr/lib/libobjc.A.dylib";
    [DllImport(ObjC)] static extern nint objc_getClass(string name);
    [DllImport(ObjC)] static extern nint sel_registerName(string name);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern nint Send(nint target, nint selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern nint Init(nint target, nint selector, nint data);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern nint Data(nint target, nint selector, byte[] bytes, nuint length);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern void SetImage(nint target, nint selector, nint image);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern void Release(nint target, nint selector);

    internal static void Set(byte[] png)
    {
        var app = Send(objc_getClass("NSApplication"), sel_registerName("sharedApplication"));
        var data = Data(objc_getClass("NSData"), sel_registerName("dataWithBytes:length:"), png, (nuint)png.Length);
        var image = Init(Send(objc_getClass("NSImage"), sel_registerName("alloc")), sel_registerName("initWithData:"), data);
        if (image == 0) return;
        try { SetImage(app, sel_registerName("setApplicationIconImage:"), image); }
        finally { Release(image, sel_registerName("release")); }
    }
}
