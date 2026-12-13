using System;
using System.Windows.Forms;

namespace DocSets
{
    internal sealed class BookmarkDateFields : FlowLayoutPanel
    {
        internal const string CreatedCaption = "Дата создания";
        internal const string ModifiedCaption = "Дата изменения";
        internal const string LastOpenedCaption = "Дата просмотра";

        private readonly Label _created = new Label { AutoSize = true };
        private readonly Label _modified = new Label { AutoSize = true };
        private readonly Label _lastOpened = new Label { AutoSize = true };

        internal BookmarkDateFields()
        {
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Dock = DockStyle.Fill;
            Margin = Padding.Empty;
            Controls.AddRange(new Control[] { _created, _modified, _lastOpened });
        }

        internal void ShowItem(DocumentItem item)
        {
            _created.Text = CreatedCaption + ": " + Format(item?.CreatedAtUtc, "—");
            _modified.Text = ModifiedCaption + ": " + Format(item?.ModifiedAtUtc, "—");
            _lastOpened.Text = LastOpenedCaption + ": " + Format(item?.LastOpenedAtUtc, "—");
            Visible = item != null;
        }

        internal static string Format(DateTimeOffset? value, string empty = "")
            => value?.ToLocalTime().ToString("g") ?? empty;
    }
}
