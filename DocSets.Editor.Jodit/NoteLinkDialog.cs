using System;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using ScintillaNET;

namespace DocSets
{
    internal sealed class NoteLinkDialog : Form
    {
        private const string BookmarkUrl = "https://docsets.local/bookmark/";
        private static readonly string[] _bookmarkNames =
        {
            "t:type", "i:sourceId", "s:symbol", "j:project", "p:path",
            "l:line", "c:column", "e:editorState"
        };
        private static readonly string[] _editorNames =
        {
            "cl:caretLineOffset", "cc:caretColumn", "sl:selectionStartLineOffset",
            "sc:selectionStartColumn", "el:selectionEndLineOffset", "ec:selectionEndColumn",
            "vl:firstVisibleLineOffset", "x:selectedText"
        };

        private readonly TextBox _caption = new TextBox { Dock = DockStyle.Fill };
        private readonly TextBox _address = new TextBox { Dock = DockStyle.Fill };
        private readonly Label _error = new Label { AutoSize = true, ForeColor = Color.Firebrick };
        private readonly Scintilla _json;
        private readonly string _internalKind;
        private readonly string _internalTarget;
        private readonly bool _bookmarkInAttribute;
        private readonly bool _editingEmbeddedBookmark;

        public string Caption => _caption.Text;
        public string Href { get; private set; }
        public string Bookmark { get; private set; }

        public NoteLinkDialog(string href, string caption, string payload, string target)
        {
            SuspendLayout();
            Text = "Редактирование ссылки";
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96, 96);
            Font = SystemFonts.MessageBoxFont;
            _caption.Text = caption;
            _address.Text = href;
            Href = href;
            _bookmarkInAttribute = !string.IsNullOrEmpty(payload);
            payload = _bookmarkInAttribute ? payload : GetPayload(href);
            var separator = target?.IndexOf(':') ?? -1;
            if (separator > 0)
            {
                var kind = target.Substring(0, separator);
                if (kind == "symbol" || kind == "file" || kind == "bookmark")
                {
                    _internalKind = kind;
                    _internalTarget = target.Substring(separator + 1);
                }
            }

            var layout = new TableLayoutPanel
            {
                ColumnCount = 1, Dock = DockStyle.Fill, Padding = new Padding(12)
            };
            Controls.Add(layout);
            AddRow(layout, new Label { Text = "Подпись", AutoSize = true });
            AddRow(layout, _caption);
            if (string.IsNullOrEmpty(payload) && _internalKind == null)
            {
                ClientSize = new Size(620, 201);
                AddRow(layout, new Label { Text = "Адрес", AutoSize = true });
                AddRow(layout, _address);
            }
            else
            {
                ClientSize = new Size(700, 500);
                MinimumSize = new Size(480, 320);
                AddRow(layout, new Label { Text = "Данные ссылки (JSON)", AutoSize = true });
                _json = new Scintilla { Dock = DockStyle.Fill, TabWidth = 2, UseTabs = false };
                _json.Styles[Style.Default].Font = "Consolas";
                _json.Styles[Style.Default].Size = 11;
                _json.StyleClearAll();
                _json.LexerName = "json";
                _json.Styles[Style.Json.PropertyName].ForeColor = Color.DarkBlue;
                _json.Styles[Style.Json.String].ForeColor = Color.Brown;
                _json.Styles[Style.Json.Number].ForeColor = Color.DarkGreen;
                _json.Styles[Style.Json.Keyword].ForeColor = Color.Blue;
                _json.Margins[0].Type = MarginType.Number;
                Shown += (_, __) => UpdateLineNumberWidth();
                _json.DpiChangedAfterParent += (_, __) => UpdateLineNumberWidth();
                _json.Text = (string.IsNullOrEmpty(payload)
                    ? new JObject { ["kind"] = _internalKind, ["target"] = _internalTarget }
                    : DecodeBookmark(payload)).ToString(Formatting.Indented);
                _editingEmbeddedBookmark = !string.IsNullOrEmpty(payload);
                AddRow(layout, _json, SizeType.Percent);
            }
            AddRow(layout, _error);
            var buttons = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, AutoSize = true
            };
            var cancel = new Button { Text = "Отмена", DialogResult = DialogResult.Cancel, AutoSize = true };
            var save = new Button { Text = "Сохранить", AutoSize = true };
            save.Click += (_, __) => ValidateAndSave();
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(save);
            AddRow(layout, buttons);
            CancelButton = cancel;
            AcceptButton = save;
            ResumeLayout(false);
        }

        private void UpdateLineNumberWidth()
        {
            _json.Margins[0].Width = _json.TextWidth(Style.LineNumber, "99999");
        }

        private static JObject DecodeBookmark(string payload)
        {
            var base64 = payload.Replace('-', '+').Replace('_', '/');
            base64 = base64.PadRight((base64.Length + 3) / 4 * 4, '=');
            var data = ReadJson(Encoding.UTF8.GetString(Convert.FromBase64String(base64)));
            Rename(data, _bookmarkNames, true);
            if (data["editorState"] is JObject state) Rename(state, _editorNames, true);
            if (data["type"]?.Type == JTokenType.Integer)
                data["type"] = ((BookmarkType)(int)data["type"]).ToString();
            return data;
        }

        private static void AddRow(TableLayoutPanel layout, Control control, SizeType size = SizeType.AutoSize)
        {
            var row = layout.RowCount++;
            layout.RowStyles.Add(new RowStyle(size, 100));
            layout.Controls.Add(control, 0, row);
        }

        private void ValidateAndSave()
        {
            try
            {
                if (_json == null)
                {
                    var href = _address.Text.Trim();
                    if (href != Href && (!Uri.TryCreate(href, UriKind.Absolute, out var uri) ||
                        !(uri.Scheme == "http" || uri.Scheme == "https" || uri.Scheme == "file" ||
                          uri.Scheme == "symbol" || uri.Scheme == "bookmark" || uri.Scheme == "mailto")))
                        throw new FormatException("Укажите допустимый адрес ссылки.");
                    Href = href;
                }
                else if (_editingEmbeddedBookmark)
                {
                    var data = ReadJson(_json.Text);
                    ValidateBookmark(data);
                    Rename((JObject)data["editorState"], _editorNames, false);
                    Rename(data, _bookmarkNames, false);
                    Bookmark = Convert.ToBase64String(Encoding.UTF8.GetBytes(data.ToString(Formatting.None)))
                        .TrimEnd('=').Replace('+', '-').Replace('/', '_');
                    Href = BookmarkUrl + (_bookmarkInAttribute
                        ? DocumentLink.EmbeddedBookmarkPrefix.TrimEnd(':')
                        : Uri.EscapeDataString(DocumentLink.EmbeddedBookmarkPrefix) + Bookmark);
                }
                else
                {
                    var data = ReadJson(_json.Text);
                    if (data["kind"]?.Type != JTokenType.String || (string)data["kind"] != _internalKind)
                        throw new FormatException($"Для этой ссылки поле kind должно быть «{_internalKind}».");
                    if (data["target"]?.Type != JTokenType.String || string.IsNullOrWhiteSpace((string)data["target"]))
                        throw new FormatException("Укажите цель ссылки в поле target.");
                    var target = ((string)data["target"]).Trim();
                    if (target != _internalTarget)
                        Href = "https://docsets.local/" + _internalKind + "/" + Uri.EscapeDataString(target);
                }
                DialogResult = DialogResult.OK;
            }
            catch (JsonReaderException exception)
            {
                _error.Text = $"Ошибка JSON: строка {exception.LineNumber}, позиция {exception.LinePosition}.";
                var line = Math.Max(0, Math.Min(_json.Lines.Count - 1, exception.LineNumber - 1));
                _json.GotoPosition(_json.Lines[line].Position);
                _json.Focus();
            }
            catch (FormatException exception)
            {
                _error.Text = exception.Message;
            }
        }

        private static void ValidateBookmark(JObject data)
        {
            if (data["type"]?.Type != JTokenType.String ||
                !Enum.TryParse((string)data["type"], true, out BookmarkType type) ||
                !Enum.IsDefined(typeof(BookmarkType), type) || type == BookmarkType.Empty)
                throw new FormatException("Поле type должно содержать тип закладки (Symbol, File или Pin).");
            if (data["path"]?.Type != JTokenType.String || string.IsNullOrWhiteSpace((string)data["path"]))
                throw new FormatException("Укажите путь в поле path.");
            ValidateIntegers(data, 1, "line", "column");
            if (!(data["editorState"] is JObject state) || state["selectedText"]?.Type != JTokenType.String)
                throw new FormatException("Укажите текст выделения в поле editorState.selectedText.");
            ValidateIntegers(state, 1, "caretColumn", "selectionStartColumn", "selectionEndColumn");
            ValidateIntegers(state, int.MinValue, "caretLineOffset", "selectionStartLineOffset",
                "selectionEndLineOffset", "firstVisibleLineOffset");
            foreach (var name in new[] { "project", "sourceId", "symbol" })
                if (data[name] != null && data[name].Type != JTokenType.String && data[name].Type != JTokenType.Null)
                    throw new FormatException($"Поле {name} должно содержать строку.");
            data["type"] = (int)type;
        }

        private static void ValidateIntegers(JObject data, int minimum, params string[] names)
        {
            foreach (var name in names)
                if (data[name]?.Type != JTokenType.Integer ||
                    !int.TryParse(data[name].ToString(), out var number) || number < minimum)
                    throw new FormatException($"Проверьте целое число в поле {name}.");
        }

        private static string GetPayload(string href)
        {
            const string scheme = "bookmark:";
            if (href.StartsWith(BookmarkUrl, StringComparison.OrdinalIgnoreCase))
                href = Uri.UnescapeDataString(href.Substring(BookmarkUrl.Length));
            else if (href.StartsWith(scheme, StringComparison.OrdinalIgnoreCase))
                href = href.Substring(scheme.Length);
            return href.StartsWith(DocumentLink.EmbeddedBookmarkPrefix, StringComparison.Ordinal)
                ? href.Substring(DocumentLink.EmbeddedBookmarkPrefix.Length) : null;
        }

        private static JObject ReadJson(string text)
        {
            using (var reader = new JsonTextReader(new StringReader(text)) { DateParseHandling = DateParseHandling.None })
            {
                var result = JObject.Load(reader,
                    new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
                if (reader.Read()) throw new FormatException("Вставьте один объект JSON.");
                return result;
            }
        }

        private static void Rename(JObject data, string[] names, bool expand)
        {
            foreach (var name in names)
            {
                var pair = name.Split(':');
                var from = pair[expand ? 0 : 1];
                var to = pair[expand ? 1 : 0];
                if (data.Property(to) != null)
                    throw new FormatException($"Используйте имя поля {from} вместо {to}.");
                var property = data.Property(from);
                property?.Replace(new JProperty(to, property.Value));
            }
        }
    }
}
