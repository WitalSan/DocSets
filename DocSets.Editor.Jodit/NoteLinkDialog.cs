using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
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

        private static readonly string[] _kinds = { "url", "symbol", "file", "bookmark", "code", "text" };
        private static readonly string[] _bookmarkTypes = { "Symbol", "File", "Pin" };

        private readonly Label _error = new Label { AutoSize = true, ForeColor = Color.Firebrick };
        private readonly Scintilla _json;
        private readonly TabControl _tabs = new TabControl { Dock = DockStyle.Fill };
        private readonly TabPage _uiTab = new TabPage("UI");
        private readonly TableLayoutPanel _commonFields = new TableLayoutPanel
            { ColumnCount = 2, RowCount = 2, AutoSize = true, Dock = DockStyle.Fill };
        private readonly ComboBox _kindChoice = new ComboBox
            { Name = "kind", Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly TextBox _captionInput = new TextBox
            { Name = "caption", Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical };
        private readonly string _originalHref;
        private readonly string _originalTarget;
        private readonly Func<string, DocumentLink, Task<DocumentLink>> _resolveTarget;
        private readonly Dictionary<string, JObject> _drafts = new Dictionary<string, JObject>();
        private JObject _data;
        private string _uiText;
        private bool _updatingCommonFields;

        public string Caption { get; private set; }
        public string Href { get; private set; }
        public string Bookmark { get; private set; }

        public NoteLinkDialog(string href, string caption, string payload, string target,
            Func<string, DocumentLink, Task<DocumentLink>> resolveTarget = null)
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
            _originalHref = href;
            _originalTarget = target;
            _resolveTarget = resolveTarget;
            _data = CreateLinkData(href, caption, payload, target);
            ClientSize = new Size(720, 560);
            MinimumSize = new Size(480, 400);

            var layout = new TableLayoutPanel
            {
                ColumnCount = 1, Dock = DockStyle.Fill, Padding = new Padding(12)
            };
            Controls.Add(layout);
            _json = new Scintilla { Dock = DockStyle.Fill, TabWidth = 2, UseTabs = false };
            _json.Name = "LinkJson";
            _tabs.Name = "LinkTabs";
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
            BuildCommonFields();
            _json.TextChanged += (_, __) => ReadCommonFieldsFromJson();
            WriteText();
            var textTab = new TabPage("Text");
            textTab.Controls.Add(_json);
            _tabs.TabPages.Add(textTab);
            _tabs.TabPages.Add(_uiTab);
            _tabs.Selecting += (_, args) =>
            {
                if (args.TabPage == _uiTab)
                    args.Cancel = !TryApply(() =>
                    {
                        ReadJsonDraft();
                        BuildFields();
                    });
            };
            AddRow(layout, _commonFields);
            AddRow(layout, _tabs, SizeType.Percent);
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

        private static JObject CreateLinkData(string href, string caption, string payload, string target)
        {
            payload = string.IsNullOrEmpty(payload) ? GetPayload(href) : payload;
            if (!string.IsNullOrEmpty(payload))
            {
                var data = DecodeBookmark(payload);
                data.AddFirst(new JProperty("caption", caption ?? ""));
                data.AddFirst(new JProperty("kind", "code"));
                return data;
            }

            var separator = target?.IndexOf(':') ?? -1;
            var kind = separator > 0 ? target.Substring(0, separator) : "";
            if (kind != "symbol" && kind != "bookmark" && kind != "file")
                return new JObject { ["kind"] = "url", ["caption"] = caption ?? "", ["target"] = href };

            var value = target.Substring(separator + 1);
            var dataForTarget = new JObject { ["kind"] = kind, ["caption"] = caption ?? "" };
            if (kind == "symbol" || kind == "file")
            {
                var parts = value.Split(new[] { '|' }, kind == "symbol" ? 3 : 2);
                if (parts.Length == 3 || (kind == "file" && parts.Length == 2))
                    dataForTarget["sourceId"] = parts[0];
                if (kind == "symbol" && parts.Length >= 2)
                    dataForTarget["project"] = parts[parts.Length - 2];
                value = parts[parts.Length - 1];
            }
            dataForTarget["target"] = value;
            return dataForTarget;
        }

        private void WriteText()
        {
            _uiText = _data.ToString(Formatting.Indented);
            _json.Text = _uiText;
            UpdateCommonFields();
            _error.Text = "";
        }

        private void BuildCommonFields()
        {
            _commonFields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _commonFields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            _commonFields.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _commonFields.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));
            _commonFields.Controls.Add(new Label
                { Text = "Тип ссылки:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
            _commonFields.Controls.Add(_kindChoice, 1, 0);
            _commonFields.Controls.Add(new Label
                { Text = "Текст ссылки:", AutoSize = true, Anchor = AnchorStyles.Top | AnchorStyles.Left }, 0, 1);
            _commonFields.Controls.Add(_captionInput, 1, 1);
            _kindChoice.Items.AddRange(new[] { "URL", "Символ", "Файл", "Закладка DocSets",
                "Выделенный фрагмент кода", "Просто текст" });
            _kindChoice.SelectedIndexChanged += async (_, __) =>
            {
                if (!_updatingCommonFields && _kindChoice.SelectedIndex >= 0)
                    await ChangeKindAsync(_kinds[_kindChoice.SelectedIndex]);
            };
            _captionInput.TextChanged += (_, __) =>
            {
                if (_updatingCommonFields) return;
                _data["caption"] = _captionInput.Text;
                WriteText();
            };
        }

        private void UpdateCommonFields()
        {
            _updatingCommonFields = true;
            try
            {
                _kindChoice.SelectedIndex = Array.IndexOf(_kinds, (string)_data["kind"]);
                var caption = (string)_data["caption"] ?? "";
                if (_captionInput.Text != caption) _captionInput.Text = caption;
            }
            finally { _updatingCommonFields = false; }
        }

        private void ReadCommonFieldsFromJson()
        {
            try
            {
                ReadJsonDraft();
                _commonFields.Enabled = _tabs.Enabled;
                _error.Text = "";
            }
            catch (Exception exception) when (exception is JsonReaderException || exception is FormatException)
            {
                _commonFields.Enabled = false;
                _error.Text = "Исправьте JSON, чтобы изменить тип или текст ссылки.";
            }
        }

        private void ReadJsonDraft()
        {
            var text = _json.Text;
            if (text == _uiText) return;
            var data = ReadJson(text);
            ValidateFields(data, false);
            var previousKind = (string)_data["kind"];
            if (previousKind != (string)data["kind"]) _drafts[previousKind] = _data;
            _data = data;
            _uiText = text;
            UpdateCommonFields();
        }

        private void BuildFields()
        {
            foreach (var old in _uiTab.Controls.Cast<Control>().ToArray())
                old.Dispose();
            var fields = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(8)
            };
            _uiTab.Controls.Add(fields);

            var kind = (string)_data["kind"];
            if (kind == "text") return;
            var properties = new List<PropertyDescriptor>();
            var grid = new PropertyGrid
            {
                Name = "LinkProperties", Dock = DockStyle.Fill,
                ToolbarVisible = false, HelpVisible = false,
                PropertySort = PropertySort.Categorized
            };

            void AddProperty(JObject data, string key, string label, string category,
                Type type, int minimum = 0)
            {
                properties.Add(new LinkProperty(data, key, label, category, type, minimum, WriteText));
            }

            const string general = "Ссылка";
            if (kind != "code")
            {
                if (kind == "symbol" || kind == "file")
                    AddProperty(_data, "sourceId", "Источник", general, typeof(string));
                if (kind == "symbol")
                    AddProperty(_data, "project", "Проект", general, typeof(string));
                var label = kind == "symbol" ? "Символ" : kind == "file" ? "Путь к файлу" :
                    kind == "bookmark" ? "Идентификатор закладки (и якорь)" : "Адрес";
                AddProperty(_data, "target", label, general, typeof(string));
                grid.SelectedObject = new LinkProperties(properties);
                AddRow(fields, grid, SizeType.Percent);
                return;
            }

            var beforeDefaults = _data.ToString(Formatting.Indented);
            if (_data["type"] == null) _data["type"] = "Symbol";
            AddProperty(_data, "type", "Тип закладки кода", general, typeof(CodeBookmarkType));
            AddProperty(_data, "sourceId", "Источник", general, typeof(string));
            AddProperty(_data, "project", "Проект", general, typeof(string));
            AddProperty(_data, "symbol", "Символ", general, typeof(string));
            AddProperty(_data, "path", "Путь к файлу", general, typeof(string));
            AddProperty(_data, "line", "Строка", general, typeof(int), 1);
            AddProperty(_data, "column", "Столбец", general, typeof(int), 1);
            var state = _data["editorState"] as JObject;
            if (state == null)
            {
                state = new JObject();
                _data["editorState"] = state;
            }
            const string selection = "Положение и выделение";
            AddProperty(state, "caretLineOffset", "Смещение строки курсора", selection, typeof(int), int.MinValue);
            AddProperty(state, "caretColumn", "Столбец курсора", selection, typeof(int), 1);
            AddProperty(state, "selectionStartLineOffset", "Смещение строки начала выделения", selection, typeof(int), int.MinValue);
            AddProperty(state, "selectionStartColumn", "Столбец начала выделения", selection, typeof(int), 1);
            AddProperty(state, "selectionEndLineOffset", "Смещение строки конца выделения", selection, typeof(int), int.MinValue);
            AddProperty(state, "selectionEndColumn", "Столбец конца выделения", selection, typeof(int), 1);
            AddProperty(state, "firstVisibleLineOffset", "Смещение первой видимой строки", selection, typeof(int), int.MinValue);
            if (state["selectedText"] == null) state["selectedText"] = "";
            var selectedText = new TextBox
            {
                Name = "selectedText", Dock = DockStyle.Fill, Multiline = true,
                ScrollBars = ScrollBars.Vertical, Text = (string)state["selectedText"] ?? ""
            };
            selectedText.TextChanged += (_, __) => { state["selectedText"] = selectedText.Text; WriteText(); };
            grid.SelectedObject = new LinkProperties(properties);
            var split = new SplitContainer
            {
                Name = "SelectedTextSplit", Dock = DockStyle.Fill, Orientation = Orientation.Horizontal,
                Size = new Size(480, 320), FixedPanel = FixedPanel.Panel2,
                Panel1MinSize = 55, Panel2MinSize = 55, SplitterDistance = 220
            };
            var textPanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1 };
            AddRow(textPanel, new Label { Text = "Выделенный текст", AutoSize = true });
            AddRow(textPanel, selectedText, SizeType.Percent);
            split.Panel1.Controls.Add(grid);
            split.Panel2.Controls.Add(textPanel);
            AddRow(fields, split, SizeType.Percent);
            if (_data.ToString(Formatting.Indented) != beforeDefaults)
                WriteText();
        }

        private async Task ChangeKindAsync(string kind)
        {
            if (!_tabs.Enabled) return;
            var previousKind = (string)_data["kind"];
            if (previousKind == kind) return;
            var previous = _data;
            _drafts[previousKind] = previous;
            _tabs.Enabled = false;
            _commonFields.Enabled = false;
            var missingPath = false;
            try
            {
                if (!_drafts.TryGetValue(kind, out var draft))
                {
                    draft = new JObject { ["kind"] = kind, ["caption"] = (string)previous["caption"] ?? "" };
                    var target = await ConvertTargetAsync(previousKind, previous, kind);
                    if (target != null && !string.IsNullOrWhiteSpace(target.Target))
                    {
                        draft[kind == "code" ? "path" : "target"] = target.Target;
                        if (!string.IsNullOrWhiteSpace(target.SourceId)) draft["sourceId"] = target.SourceId;
                        if (kind == "symbol" && !string.IsNullOrWhiteSpace(target.Project))
                            draft["project"] = target.Project;
                    }
                    else
                    {
                        missingPath = kind == "file" && (previousKind == "symbol" || previousKind == "bookmark");
                    }
                    if (kind == "code" && previousKind == "symbol")
                    {
                        draft["symbol"] = (string)previous["target"];
                        draft["project"] = (string)previous["project"];
                    }
                }
                if (IsDisposed) return;
                draft["caption"] = (string)previous["caption"] ?? "";
                _data = draft;
                WriteText();
                BuildFields();
                if (missingPath) _error.Text = "Не удалось определить путь автоматически. Укажите его в свойствах.";
            }
            catch (Exception exception)
            {
                if (IsDisposed) return;
                _data = previous;
                UpdateCommonFields();
                BuildFields();
                _error.Text = exception.Message;
            }
            finally
            {
                if (!IsDisposed) _tabs.Enabled = _commonFields.Enabled = true;
            }
        }

        private async Task<DocumentLink> ConvertTargetAsync(string previousKind, JObject data, string kind)
        {
            var value = (string)data["target"];
            var sourceId = (string)data["sourceId"];
            var project = (string)data["project"];
            if (previousKind == "code")
            {
                if (kind == "file") return new DocumentLink { Target = (string)data["path"], SourceId = sourceId };
                if (kind == "symbol")
                    return new DocumentLink { Target = (string)data["symbol"], SourceId = sourceId, Project = project };
            }
            if (kind == "file" && previousKind == "url" &&
                Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.IsFile)
                return new DocumentLink { Target = uri.LocalPath };
            if (kind == "code" && previousKind == "file")
                return new DocumentLink { Target = value, SourceId = sourceId };
            if (_resolveTarget == null) return null;
            if (previousKind == "symbol" && (kind == "file" || kind == "code"))
                return await _resolveTarget("file", new DocumentLink
                {
                    Kind = DocumentLinkKind.Symbol, Target = value, SourceId = sourceId, Project = project
                });
            if (previousKind == "bookmark" && (kind == "file" || kind == "symbol" || kind == "code"))
                return await _resolveTarget(kind == "code" ? "file" : kind,
                    new DocumentLink { Kind = DocumentLinkKind.Bookmark, Target = value });
            return null;
        }

        private enum CodeBookmarkType { Symbol, File, Pin }

        private sealed class LinkProperties : CustomTypeDescriptor
        {
            private readonly PropertyDescriptorCollection _properties;

            public LinkProperties(List<PropertyDescriptor> properties)
            {
                _properties = new PropertyDescriptorCollection(properties.ToArray(), true);
            }

            public override PropertyDescriptorCollection GetProperties() => _properties;
            public override PropertyDescriptorCollection GetProperties(Attribute[] attributes) => _properties;
            public override object GetPropertyOwner(PropertyDescriptor descriptor) => this;
        }

        private sealed class LinkProperty : PropertyDescriptor
        {
            private readonly JObject _data;
            private readonly int _minimum;
            private readonly Action _changed;

            public LinkProperty(JObject data, string key, string label, string category, Type type,
                int minimum, Action changed)
                : base(key, new Attribute[] { new DisplayNameAttribute(label), new CategoryAttribute(category) })
            {
                _data = data;
                _minimum = minimum;
                _changed = changed;
                PropertyType = type;
                if (type == typeof(int) && data[key] == null)
                    data[key] = Math.Max(0, minimum);
            }

            public override Type ComponentType => typeof(LinkProperties);
            public override Type PropertyType { get; }
            public override bool IsReadOnly => false;
            public override bool CanResetValue(object component) => false;
            public override void ResetValue(object component) { }
            public override bool ShouldSerializeValue(object component) => false;

            public override object GetValue(object component)
            {
                if (PropertyType == typeof(int)) return (int)_data[Name];
                var text = (string)_data[Name] ?? "";
                return PropertyType == typeof(CodeBookmarkType)
                    ? (object)Enum.Parse(typeof(CodeBookmarkType), text) : text;
            }

            public override void SetValue(object component, object value)
            {
                if (value is int number)
                {
                    if (number < _minimum)
                        throw new ArgumentOutOfRangeException(nameof(value), $"Значение должно быть не меньше {_minimum}.");
                    _data[Name] = number;
                }
                else
                {
                    _data[Name] = value?.ToString() ?? "";
                }
                _changed();
                OnValueChanged(component, EventArgs.Empty);
            }
        }

        private static JObject DecodeBookmark(string payload)
        {
            var base64 = payload.Replace('-', '+').Replace('_', '/');
            base64 = base64.PadRight((base64.Length + 3) / 4 * 4, '=');
            var data = ReadJson(Encoding.UTF8.GetString(Convert.FromBase64String(base64)));
            Rename(data, _bookmarkNames, true);
            if (data["editorState"] is JObject state) Rename(state, _editorNames, true);
            if (data["type"]?.Type == JTokenType.Integer)
            {
                var type = (BookmarkType)(int)data["type"];
                data["type"] = type == BookmarkType.Symbol ? "Symbol" : type.ToString();
            }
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
            if (!_tabs.Enabled) return;
            TryApply(() =>
            {
                var data = ReadJson(_json.Text);
                ValidateFields(data, true);
                var kind = (string)data["kind"];
                var target = ((string)data["target"] ?? "").Trim();
                Caption = (string)data["caption"] ?? "";
                Bookmark = null;
                if (kind == "text")
                {
                    Href = null;
                }
                else if (kind == "url")
                {
                    if (target != _originalHref && (!Uri.TryCreate(target, UriKind.Absolute, out var uri) ||
                        !(uri.Scheme == "http" || uri.Scheme == "https" || uri.Scheme == "mailto")))
                        throw new FormatException("Укажите допустимый адрес ссылки.");
                    Href = target;
                }
                else if (kind == "code")
                {
                    ValidateBookmark(data);
                    data.Remove("kind");
                    data.Remove("caption");
                    Rename((JObject)data["editorState"], _editorNames, false);
                    Rename(data, _bookmarkNames, false);
                    Bookmark = Convert.ToBase64String(Encoding.UTF8.GetBytes(data.ToString(Formatting.None)))
                        .TrimEnd('=').Replace('+', '-').Replace('/', '_');
                    Href = BookmarkUrl + DocumentLink.EmbeddedBookmarkPrefix.TrimEnd(':');
                }
                else
                {
                    var source = ((string)data["sourceId"] ?? "").Trim();
                    var project = ((string)data["project"] ?? "").Trim();
                    if (source.Contains("|") || project.Contains("|"))
                        throw new FormatException("Источник и проект не должны содержать символ |.");
                    if (kind == "symbol" && (project.Length > 0 || source.Length > 0))
                        target = project + "|" + target;
                    if ((kind == "symbol" || kind == "file") && source.Length > 0)
                        target = source + "|" + target;
                    Href = kind + ":" + target == _originalTarget ? _originalHref :
                        "https://docsets.local/" + kind + "/" + Uri.EscapeDataString(target);
                }
                DialogResult = DialogResult.OK;
            });
        }

        private bool TryApply(Action action)
        {
            try
            {
                action();
                _error.Text = "";
                return true;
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
            return false;
        }

        private static void ValidateFields(JObject data, bool saving)
        {
            if (data["kind"]?.Type != JTokenType.String || !Array.Exists(_kinds, k => k == (string)data["kind"]))
                throw new FormatException("Выберите допустимый тип в поле kind.");
            ValidateStrings(data, "caption", "target", "sourceId", "project", "symbol", "path", "type");
            if ((string)data["kind"] == "text") return;
            if ((string)data["kind"] != "code")
            {
                if (saving && string.IsNullOrWhiteSpace((string)data["target"]))
                    throw new FormatException("Укажите цель ссылки в поле target.");
                return;
            }

            if (data["type"] != null && !Array.Exists(_bookmarkTypes, t => t == (string)data["type"]))
                throw new FormatException("Укажите Symbol, File или Pin в поле type.");
            ValidateIntegers(data, 1, saving, "line", "column");
            if (data["editorState"] == null && !saving) return;
            if (!(data["editorState"] is JObject state))
                throw new FormatException("Поле editorState должно содержать объект.");
            ValidateStrings(state, "selectedText");
            ValidateIntegers(state, 1, saving, "caretColumn", "selectionStartColumn", "selectionEndColumn");
            ValidateIntegers(state, int.MinValue, saving, "caretLineOffset", "selectionStartLineOffset",
                "selectionEndLineOffset", "firstVisibleLineOffset");
        }

        private static void ValidateStrings(JObject data, params string[] names)
        {
            foreach (var name in names)
                if (data[name] != null && data[name].Type != JTokenType.String && data[name].Type != JTokenType.Null)
                    throw new FormatException($"Поле {name} должно содержать строку.");
        }

        private static void ValidateBookmark(JObject data)
        {
            if (data["type"]?.Type != JTokenType.String ||
                !Enum.TryParse((string)data["type"], true, out BookmarkType type) ||
                !Enum.IsDefined(typeof(BookmarkType), type) || type == BookmarkType.Empty)
                throw new FormatException("Поле type должно содержать тип закладки (Symbol, File или Pin).");
            if (data["path"]?.Type != JTokenType.String || string.IsNullOrWhiteSpace((string)data["path"]))
                throw new FormatException("Укажите путь в поле path.");
            if (!(data["editorState"] is JObject state) || state["selectedText"]?.Type != JTokenType.String)
                throw new FormatException("Укажите текст выделения в поле editorState.selectedText.");
            data["type"] = (int)type;
        }

        private static void ValidateIntegers(JObject data, int minimum, bool required, params string[] names)
        {
            foreach (var name in names)
                if ((required || data[name] != null) &&
                    (data[name]?.Type != JTokenType.Integer ||
                    !int.TryParse(data[name].ToString(), out var number) || number < minimum))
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
