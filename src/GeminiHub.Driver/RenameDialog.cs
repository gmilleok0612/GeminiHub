using System;
using System.Drawing;
using System.Windows.Forms;
using GeminiHub.Core;

namespace ASCOM.GeminiHubAdv3
{
    /// <summary>Small "type a name" box. Result: null = cancelled, "" = reset to the default.</summary>
    internal sealed class RenameDialog : Form
    {
        private readonly TextBox _t;

        private RenameDialog(string what, string current, string deflt)
        {
            Text = L.T("Rename", "重命名");
            if (L.Zh) Font = new Font("Microsoft YaHei UI", 9f);
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(330, 120); AutoScaleMode = AutoScaleMode.Font;
            var l = new Label { Left = 12, Top = 12, Width = 306, Height = 20, Text = L.T("Name for " + what + " (max " + SwitchTable.MaxName + " characters):", what + " 的名称（最多 " + SwitchTable.MaxName + " 个字符）：") };
            _t = new TextBox { Left = 12, Top = 36, Width = 306, MaxLength = SwitchTable.MaxName, Text = current };
            var ok = new Button { Text = "OK", Left = 154, Top = 76, Width = 76, DialogResult = DialogResult.OK };
            var cancel = new Button { Text = L.T("Cancel", "取消"), Left = 242, Top = 76, Width = 76, DialogResult = DialogResult.Cancel };
            var reset = new Button { Text = L.T("Default", "默认"), Left = 12, Top = 76, Width = 76 };
            reset.Click += (s, e) => _t.Text = "";
            toolTip(reset, L.T("Clears the name: the default (" + deflt + ") comes back", "清除名称：恢复默认（" + deflt + "）"));
            Controls.AddRange(new Control[] { l, _t, reset, ok, cancel });
            AcceptButton = ok; CancelButton = cancel;
            Shown += (s, e) => { _t.SelectAll(); _t.Focus(); };
        }

        private static void toolTip(Control c, string text) { var t = new ToolTip(); t.SetToolTip(c, text); }

        /// <summary>Returns the new name (""= default), or null when cancelled.</summary>
        public static string? Ask(IWin32Window owner, string what, string current, string deflt)
        {
            using (var d = new RenameDialog(what, current, deflt))
                return d.ShowDialog(owner) == DialogResult.OK ? d._t.Text.Trim() : null;
        }
    }
}
