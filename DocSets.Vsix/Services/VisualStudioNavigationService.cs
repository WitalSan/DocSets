using EnvDTE;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace DocSets
{
    /// <summary>
    /// Переход к файлам и символам средствами Visual Studio и Roslyn.
    /// </summary>
    internal sealed class VisualStudioNavigationService : INavigationService, ISymbolFileResolver,
        INoteCodeNavigationService
    {
        private readonly AsyncPackage _package;
        private readonly RoslynBookmarkResolver _roslyn;
        private readonly Func<DocumentItem, string> _pathResolver;

        public VisualStudioNavigationService(
            AsyncPackage package,
            RoslynBookmarkResolver roslyn,
            Func<DocumentItem, string> pathResolver)
        {
            _package = package ?? throw new ArgumentNullException(nameof(package));
            _roslyn = roslyn ?? throw new ArgumentNullException(nameof(roslyn));
            _pathResolver = pathResolver ?? throw new ArgumentNullException(nameof(pathResolver));
        }

        public async Task<bool> OpenBookmarkAsync(DocumentItem item)
        {
            if (item == null) return false;

            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();

            if (item.Type != BookmarkType.File && await _roslyn.TryOpenBookmarkBySymbolAsync(item))
            {
                return true;
            }

            var fullPath = ResolveExistingFile(item);
            if (fullPath == null) return false;

            await _roslyn.OpenFileAtAsync(
                fullPath,
                Math.Max(1, item.Line),
                Math.Max(1, item.Column));
            await _roslyn.RestoreEditorStateAsync(item, Math.Max(1, item.Line));
            return true;
        }

        public async Task<bool> OpenFileAsync(DocumentItem file)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            var fullPath = ResolveExistingFile(file);
            if (fullPath == null) return false;

            var dte = await _package.GetServiceAsync(typeof(DTE)) as DTE;
            return dte?.ItemOperations.OpenFile(fullPath) != null;
        }

        private string ResolveExistingFile(DocumentItem file)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (file == null) return null;
            var fullPath = _pathResolver(file);
            if (File.Exists(fullPath)) return fullPath;
            VsShellUtilities.ShowMessageBox(
                _package,
                $"Файл не найден:{Environment.NewLine}{fullPath}",
                "DocSets",
                OLEMSGICON.OLEMSGICON_WARNING,
                OLEMSGBUTTON.OLEMSGBUTTON_OK,
                OLEMSGDEFBUTTON.OLEMSGDEFBUTTON_FIRST);
            return null;
        }

        public Task<bool> OpenSymbolAsync(string symbol, string project)
        {
            return _roslyn.TryOpenSymbolAsync(symbol, project);
        }

        public async Task<string> FindSymbolFileAsync(string symbol, string project)
        {
            var location = await _roslyn.FindStoredSymbolLocationAsync(symbol, project);
            return location?.SourceTree?.FilePath;
        }

        public Task OpenUrlAsync(string url)
        {
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
                VsShellUtilities.OpenSystemBrowser(uri.AbsoluteUri);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<string>> FindNoteCodeNamesAsync(IReadOnlyList<string> names)
            => _roslyn.FindNoteCodeNamesAsync(names);

        public Task<IReadOnlyList<NoteCodeTarget>> FindNoteCodeTargetsAsync(
            string name, string preferredProject)
            => _roslyn.FindNoteCodeTargetsAsync(name, preferredProject);

        public async Task<bool> OpenNoteCodeTargetAsync(string name, NoteCodeTarget target)
        {
            var fresh = await _roslyn.FindNoteCodeTargetsAsync(name, target.Project);
            var matches = fresh.Where(item => item.ProjectId == target.ProjectId &&
                item.DeclarationId == target.DeclarationId).ToArray();
            var inFile = matches.Where(item =>
                string.Equals(item.Path, target.Path, StringComparison.OrdinalIgnoreCase)).ToArray();
            var current = inFile.Length == 1 ? inFile[0] : matches.Length == 1 ? matches[0] :
                inFile.FirstOrDefault(item => item.Line == target.Line && item.Column == target.Column);
            if (current == null) return false;
            await _roslyn.OpenFileAtAsync(current.Path, current.Line, current.Column);
            return true;
        }
    }
}
