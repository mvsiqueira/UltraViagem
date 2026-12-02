using System.Runtime.InteropServices;
using System.Windows.Interop;
using Microsoft.Win32.SafeHandles;

namespace UltraViagem.App;

/// <summary>
/// Cursores de arrastar do Windows (os mesmos que o drag-and-drop padrão mostra: mover e copiar com "+").
/// Usados no arrasto feito à mão dos blocos do roteiro, para ficar igual às outras telas.
/// Ficam como recursos 2 (mover) e 3 (copiar) do ole32.dll; se não carregarem, cai para um cursor padrão.
/// </summary>
internal static class OleDragCursors
{
    public static System.Windows.Input.Cursor Move { get; } = Load(2) ?? System.Windows.Input.Cursors.SizeAll;
    public static System.Windows.Input.Cursor Copy { get; } = Load(3) ?? System.Windows.Input.Cursors.Cross;

    private const uint LoadLibraryAsDatafile = 0x2;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibraryEx(string fileName, IntPtr reserved, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadCursor(IntPtr instance, IntPtr cursorId);

    private static System.Windows.Input.Cursor? Load(int id)
    {
        try
        {
            var module = LoadLibraryEx("ole32.dll", IntPtr.Zero, LoadLibraryAsDatafile);
            if (module == IntPtr.Zero) return null;
            var handle = LoadCursor(module, (IntPtr)id);
            return handle == IntPtr.Zero ? null : CursorInteropHelper.Create(new SharedCursorHandle(handle));
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Cursor de recurso compartilhado: não deve ser destruído.</summary>
    private sealed class SharedCursorHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public SharedCursorHandle(IntPtr handle) : base(ownsHandle: false) => SetHandle(handle);
        protected override bool ReleaseHandle() => true;
    }
}
