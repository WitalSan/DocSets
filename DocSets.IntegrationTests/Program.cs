using System;
using System.IO;

namespace DocSets.Tests
{
    internal static class Program
    {
        internal static readonly string TracePath = Path.Combine(
            Path.GetTempPath(), "DocSets.JoditIntegration.log");

        internal static void Trace(string message)
            => File.AppendAllText(TracePath, DateTime.Now.ToString("O") + " " + message + Environment.NewLine);

        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                File.WriteAllText(TracePath, string.Empty);
                Trace("Запуск процесса.");
                var filter = args != null && args.Length > 0
                    ? args[0].Trim().ToLowerInvariant()
                    : "all";
                if (filter == "all" || filter == "jodit")
                    new JoditIntegrationTests()
                        .HtmlTableFormattingAndAssetLinkRoundTripThroughJodit();
                if (filter == "all" || filter == "drop")
                    new ExternalSymbolDropIntegrationTests()
                        .ExternalDropPipelineInsertsJoditHtmlLink();
                if (filter == "all" || filter == "links")
                    new ExternalSymbolDropIntegrationTests()
                        .NoteLinksOpenNotesAndAnchors();
                if (filter == "all" || filter == "search")
                    BookmarkSearchColumnsIntegrationTests.Run();
                if (filter == "onenote")
                {
                    var notebookPath = args.Length > 1 ? args[1] :
                        @"D:\-Projects-\VS\DocSets\-OneNote.Test-\SigmaIT-Собеседования";
                    new OneNoteImportIntegrationTests()
                        .ImportsLocalNotebookThroughComAndProductionService(notebookPath);
                }
                Console.WriteLine("Интеграционные тесты пройдены.");
                Trace("Тест пройден.");
                return 0;
            }
            catch (Exception exception)
            {
                Trace("Ошибка: " + exception);
                Console.Error.WriteLine(exception);
                return 1;
            }
        }
    }
}
