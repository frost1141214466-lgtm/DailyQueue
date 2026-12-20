using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

// A layered, transparent HWND lets input reach windows in other processes.
// WPF hit testing alone would only suppress input inside this window.
internal static class PassiveOverlay
{
    const int ExStyle=-20;
    const int Layered=0x00080000, Transparent=0x20, NoActivate=0x08000000, ToolWindow=0x80;
    const int Required=Layered|Transparent|NoActivate|ToolWindow;
    const int HitTest=0x84, MouseActivate=0x21;

    [DllImport("user32.dll",EntryPoint="GetWindowLongW",SetLastError=true)]
    static extern int ReadStyle(IntPtr hwnd,int index);
    [DllImport("user32.dll",EntryPoint="SetWindowLongW",SetLastError=true)]
    static extern int WriteStyle(IntPtr hwnd,int index,int value);

    static IntPtr NoInput(IntPtr hwnd,int message,IntPtr wParam,IntPtr lParam,ref bool handled) {
        if(message==HitTest){handled=true;return new IntPtr(-1);}  // HTTRANSPARENT
        if(message==MouseActivate){handled=true;return new IntPtr(3);}  // MA_NOACTIVATE
        return IntPtr.Zero;
    }

    // Install the hook and styles while hidden, before any visible frame.
    internal static bool Attach(Window view) {
        if(view.IsVisible || !view.AllowsTransparency || view.ShowActivated ||
           view.Focusable || view.IsHitTestVisible)return false;
        IntPtr hwnd=new WindowInteropHelper(view).EnsureHandle();
        var source=HwndSource.FromHwnd(hwnd);
        if(source==null)return false;
        source.AddHook(NoInput);
        int flags=ReadStyle(hwnd,ExStyle);
        if(flags==0 && Marshal.GetLastWin32Error()!=0)return false;
        WriteStyle(hwnd,ExStyle,flags|Required);
        return Verified(view);
    }

    internal static bool Verified(Window view) {
        IntPtr hwnd=new WindowInteropHelper(view).Handle;
        return hwnd!=IntPtr.Zero && (ReadStyle(hwnd,ExStyle)&Required)==Required
               && !view.IsActive && !view.ShowActivated && !view.Focusable && !view.IsHitTestVisible;
    }
}
