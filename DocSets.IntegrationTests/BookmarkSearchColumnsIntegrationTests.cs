using System;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Newtonsoft.Json;

namespace DocSets.Tests
{
    internal static class BookmarkSearchColumnsIntegrationTests
    {
        internal static void Run()
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try { VerifyColumns(); }
                catch (Exception exception) { failure = exception; }
            }) { IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            if (!thread.Join(TimeSpan.FromSeconds(15)))
                throw new TimeoutException("Проверка колонок поиска не завершилась.");
            if (failure != null) throw new InvalidOperationException("Ошибка проверки колонок поиска.", failure);
        }

        private static void VerifyColumns()
        {
            using (var control = new BookmarkSearchResultsControl(false))
            using (var menu = new ContextMenuStrip())
            {
                var list = control.Controls.OfType<TableLayoutPanel>().Single().Controls.OfType<ListView>().Single();
                var initial = new[] { Result("Новая", 2024), Result("Без даты", null), Result("Старая", 2004) };
                control.SetResults(initial, 0);

                control.PopulateColumnMenu(menu, "lastOpened");
                Click(menu, BookmarkDateFields.CreatedCaption);
                Assert.True(!list.Columns.ContainsKey("created"));
                control.PopulateColumnMenu(menu, "lastOpened");
                Click(menu, "Сдвинуть колонку влево");
                Assert.True(list.Columns["lastOpened"].DisplayIndex < list.Columns["modified"].DisplayIndex);
                Assert.Equal(initial[0].Item.Name, list.Items[0].SubItems[list.Columns["bookmark"].Index].Text);
                Assert.Equal(BookmarkDateFields.Format(initial[0].Item.LastOpenedAtUtc),
                    list.Items[0].SubItems[list.Columns["lastOpened"].Index].Text);

                control.PopulateColumnMenu(menu, "lastOpened");
                Click(menu, "По возрастанию");
                Assert.True(control.OrderResults(initial).SequenceEqual(new[] { initial[2], initial[0], initial[1] }));
                control.PopulateColumnMenu(menu, "lastOpened");
                Click(menu, "По убыванию");
                Assert.True(control.OrderResults(initial).SequenceEqual(new[] { initial[0], initial[2], initial[1] }));

                var saved = JsonConvert.DeserializeObject<SolutionLocalState>(JsonConvert.SerializeObject(new SolutionLocalState
                {
                    SearchColumns = control.CaptureColumns(),
                    SearchSortColumn = control.SortColumn,
                    SearchSortDescending = control.SortDescending
                }));
                control.RestoreColumns(null, null, false);
                control.RestoreColumns(saved.SearchColumns, saved.SearchSortColumn, saved.SearchSortDescending);
                Assert.True(!list.Columns.ContainsKey("created"));
                Assert.True(list.Columns["lastOpened"].DisplayIndex < list.Columns["modified"].DisplayIndex);
                Assert.True(control.SortDescending);
                control.PopulateColumnMenu(menu, "lastOpened");
                Click(menu, "Без сортировки");
                Assert.True(control.OrderResults(initial).SequenceEqual(initial));
            }
        }

        private static void Click(ContextMenuStrip menu, string caption)
            => menu.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == caption).PerformClick();

        private static BookmarkSearchResult Result(string name, int? year)
            => new BookmarkSearchResult
            {
                Item = new DocumentItem
                {
                    Name = name,
                    LastOpenedAtUtc = year.HasValue ? new DateTimeOffset(year.Value, 1, 1, 0, 0, 0, TimeSpan.Zero) : (DateTimeOffset?)null
                }
            };
    }
}
