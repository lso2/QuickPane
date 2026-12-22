// PointerButton.cs
// Purpose: whether the primary mouse button is down at this moment.
// Reason: the edges of Explorer windows and file dialogs keep their state while the button is held, and the pointer runs ahead of a sized window.
// Defines: PointerButton.
// Doc: docs/notes/QuickPane/Interop/PointerButton.cs.md
using System.Runtime.InteropServices;

namespace QuickPane.Interop
{
    internal static class PointerButton
    {
        private const int VK_LBUTTON = 0x01;
        private const int VK_RBUTTON = 0x02;
        private const int SM_SWAPBUTTON = 23;

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        /// <summary>True while the primary button is down. GetAsyncKeyState reads the physical buttons, and the
        /// primary one is the right button when the buttons are swapped in Settings.</summary>
        public static bool IsDown()
        {
            int key = NativeMethods.GetSystemMetrics(SM_SWAPBUTTON) != 0 ? VK_RBUTTON : VK_LBUTTON;
            return (GetAsyncKeyState(key) & 0x8000) != 0;
        }
    }
}
