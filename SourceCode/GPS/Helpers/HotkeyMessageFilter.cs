using System;
using System.Windows.Forms;

namespace AgOpenGPS.Helpers
{
    public sealed class HotkeyMessageFilter : IMessageFilter, IDisposable
    {
        private readonly FormGPS _mf;

        private const int WM_KEYDOWN = 0x0100;
        private const int WM_SYSKEYDOWN = 0x0104;

        public HotkeyMessageFilter(FormGPS mf) => _mf = mf ?? throw new ArgumentNullException(nameof(mf));
        public bool Enabled { get; set; } = true;

        public bool PreFilterMessage(ref Message m)
        {
            if (!Enabled) return false;
            if (m.Msg != WM_KEYDOWN && m.Msg != WM_SYSKEYDOWN) return false;

            // The message target is the control that currently receives the key.
            // This also works for controls hosted inside embedded child forms.
            if (IsTextInputControl(Control.FromHandle(m.HWnd))) return false;

            // Fallback for native edit handles that are not mapped by FromHandle.
            foreach (Form form in Application.OpenForms)
            {
                if (HasFocusedTextInput(form)) return false;
            }

            var key = (Keys)m.WParam.ToInt32();
            var mods = Control.ModifierKeys;

            // Let FormGPS do the handling only when focus is not in an editor.
            return _mf.HandleAppWideKey(key, mods);
        }

        private static bool IsTextInputControl(Control control)
        {
            while (control != null)
            {
                if (control is TextBoxBase) return true;

                // Editable ComboBoxes (e.g. AgroChem product autocomplete)
                // receive normal text input and must not trigger AgOpenGPS hotkeys.
                if (control is ComboBox combo && combo.DropDownStyle == ComboBoxStyle.DropDown)
                    return true;

                control = control.Parent;
            }

            return false;
        }

        private static bool HasFocusedTextInput(Control parent)
        {
            if (parent == null || !parent.ContainsFocus) return false;
            if (parent is TextBoxBase) return true;
            if (parent is ComboBox combo && combo.DropDownStyle == ComboBoxStyle.DropDown)
                return true;

            foreach (Control child in parent.Controls)
            {
                if (child.ContainsFocus && HasFocusedTextInput(child))
                    return true;
            }

            return false;
        }

        public void Dispose() { }
    }
}