using EnvDTE;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Text;
using Microsoft.VisualStudio.ComponentModelHost;
using Microsoft.VisualStudio.LanguageServices;
using Microsoft.VisualStudio.Shell;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace DocSets
{
    internal sealed class RoslynBookmarkResolver
    {
        private readonly AsyncPackage package;
        private readonly EditorStateService editorState;

        private static readonly SymbolDisplayFormat StoredSymbolFormat = new SymbolDisplayFormat(
            globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Omitted,
            typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
            memberOptions: SymbolDisplayMemberOptions.IncludeContainingType,
            parameterOptions: SymbolDisplayParameterOptions.None,
            genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
            miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes);

        private static readonly SymbolDisplayFormat LegacyStoredSymbolFormat = SymbolDisplayFormat.FullyQualifiedFormat;
        private static readonly SymbolDisplayFormat NoteSymbolFormat = new SymbolDisplayFormat(
            typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
            memberOptions: SymbolDisplayMemberOptions.IncludeContainingType);

        private static readonly SymbolDisplayFormat BookmarkNameFormat = new SymbolDisplayFormat(
            typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypes,
            memberOptions: SymbolDisplayMemberOptions.IncludeContainingType,
            parameterOptions: SymbolDisplayParameterOptions.None,
            genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
            miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes);

        private static readonly SymbolDisplayFormat SnapshotSignatureFormat = new SymbolDisplayFormat(
            typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameOnly,
            memberOptions: SymbolDisplayMemberOptions.IncludeType | SymbolDisplayMemberOptions.IncludeParameters,
            parameterOptions: SymbolDisplayParameterOptions.IncludeType | SymbolDisplayParameterOptions.IncludeName | SymbolDisplayParameterOptions.IncludeParamsRefOut | SymbolDisplayParameterOptions.IncludeDefaultValue,
            genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
            miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes);

        public RoslynBookmarkResolver(AsyncPackage package)
        {
            this.package = package ?? throw new ArgumentNullException(nameof(package));
            editorState = new EditorStateService(package);
        }

        public Task<DocumentItem> CreateBookmarkFromActiveDocumentAsync(string solutionDirectory, Func<string, string> toRelativePath)
        {
            return CreateBookmarkFromActiveDocumentAsync(solutionDirectory, toRelativePath, containingTypeOnly: false);
        }

        public Task<DocumentItem> CreateClassBookmarkFromActiveDocumentAsync(string solutionDirectory, Func<string, string> toRelativePath)
        {
            return CreateBookmarkFromActiveDocumentAsync(solutionDirectory, toRelativePath, containingTypeOnly: true);
        }

        private async Task<DocumentItem> CreateBookmarkFromActiveDocumentAsync(
            string solutionDirectory,
            Func<string, string> toRelativePath,
            bool containingTypeOnly)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();

            var dte = await package.GetServiceAsync(typeof(DTE)) as DTE;
            var activeDocument = dte?.ActiveDocument;
            if (activeDocument == null || string.IsNullOrWhiteSpace(activeDocument.FullName))
            {
                return null;
            }

            var selection = activeDocument.Selection as TextSelection;
            var line = Math.Max(1, selection?.ActivePoint.Line ?? 1);
            var column = Math.Max(1, selection?.ActivePoint.LineCharOffset ?? 1);
            var path = activeDocument.FullName;

            var item = new DocumentItem
            {
                Name = GetFallbackName(activeDocument, selection, line),
                Path = toRelativePath?.Invoke(path) ?? path,
                Line = line,
                Column = column
            };

            item.EditorState = await editorState.CaptureAsync(line);

            try
            {
                var workspace = await GetWorkspaceAsync();
                var document = FindDocument(workspace, path);
                if (document == null)
                {
                    return containingTypeOnly ? null : item;
                }

                var text = await document.GetTextAsync();
                var position = ToTextPosition(text, line, column);
                var semanticModel = await document.GetSemanticModelAsync();
                var root = await document.GetSyntaxRootAsync();
                if (semanticModel == null || root == null)
                {
                    return containingTypeOnly ? null : item;
                }

                var symbol = GetNearestDeclaredSymbol(root, semanticModel, position);
                if (containingTypeOnly)
                {
                    symbol = symbol as INamedTypeSymbol ?? symbol?.ContainingType;
                }

                if (symbol == null)
                {
                    return containingTypeOnly ? null : item;
                }

                item.Name = CreateDisplayName(symbol);
                item.Symbol = symbol.ToDisplayString(StoredSymbolFormat);
                item.IsMethodSymbol = symbol.Kind == SymbolKind.Method;
                item.Project = document.Project.Name ?? "";
                var symbolLocation = symbol.Locations.FirstOrDefault(x => x.IsInSource);
                var symbolAnchorLine = symbolLocation?.GetLineSpan().StartLinePosition.Line + 1 ?? line;
                var previewStartLine = symbolAnchorLine;
                var previewEndLine = symbolAnchorLine + 19;

                var syntaxReference = symbol.DeclaringSyntaxReferences.FirstOrDefault();
                if (syntaxReference != null)
                {
                    var declaration = await syntaxReference.GetSyntaxAsync();
                    var declarationSpan = declaration.GetLocation().GetLineSpan();
                    var declarationStartLine = declarationSpan.StartLinePosition.Line + 1;
                    var declarationEndLine = declarationSpan.EndLinePosition.Line + 1;

                    previewStartLine = GetAttachedCommentStartLine(text, declarationStartLine);
                    previewEndLine = Math.Min(declarationEndLine, previewStartLine + 19);
                }

                item.EditorState = await editorState.CaptureAsync(symbolAnchorLine, previewStartLine, previewEndLine);
                item.EditorState.SymbolSnapshots = await CreateSymbolSnapshotsAsync(symbol);
            }
            catch
            {
                // Roslyn is a best-effort enhancement for ordinary bookmarks.
                // A class folder requires a resolved containing type.
                if (containingTypeOnly)
                {
                    return null;
                }
            }

            return item;
        }

        private static async Task<List<SymbolSnapshot>> CreateSymbolSnapshotsAsync(ISymbol symbol)
        {
            var chain = new List<ISymbol>();
            for (var current = symbol; current != null; current = current.ContainingSymbol)
            {
                var ns = current as INamespaceSymbol;
                if (current.Kind != SymbolKind.Assembly && current.Kind != SymbolKind.NetModule && ns?.IsGlobalNamespace != true) chain.Add(current);
            }
            chain.Reverse();
            var result = new List<SymbolSnapshot>();
            foreach (var current in chain)
            {
                result.Add(new SymbolSnapshot { Symbol = current.ToDisplayString(StoredSymbolFormat), Name = current.Name,
                    Kind = current.Kind.ToString(), Signature = current.ToDisplayString(SnapshotSignatureFormat),
                    Comment = await ExtractAttachedCommentAsync(current) });
            }
            return result;
        }

        private static async Task<string> ExtractAttachedCommentAsync(ISymbol symbol)
        {
            var reference = symbol.DeclaringSyntaxReferences.FirstOrDefault();
            if (reference == null) return null;
            var declaration = await reference.GetSyntaxAsync();
            var text = declaration.SyntaxTree.GetText();
            var declarationLine = declaration.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
            var commentLine = GetAttachedCommentStartLine(text, declarationLine);
            if (commentLine >= declarationLine) return null;
            var value = string.Join(Environment.NewLine, Enumerable.Range(commentLine - 1, declarationLine - commentLine).Select(i => text.Lines[i].ToString()));
            value = Regex.Replace(value, @"^\s*/\*+|\*/\s*$", "", RegexOptions.Multiline);
            value = Regex.Replace(value, @"(?m)^\s*(?:///+|\*)\s?", "");
            value = Regex.Replace(value, @"<[^>]+>", "").Replace("&lt;", "<").Replace("&gt;", ">").Replace("&amp;", "&");
            var lines = value.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None).Select(x => x.Trim()).Where(x => x.Length > 0);
            value = string.Join(Environment.NewLine, lines);
            return value.Length == 0 ? null : value;
        }



        private static int GetAttachedCommentStartLine(SourceText text, int declarationStartLine)
        {
            if (text == null || text.Lines.Count == 0 || declarationStartLine <= 1)
            {
                return declarationStartLine;
            }

            var lineIndex = Math.Min(text.Lines.Count - 1, declarationStartLine - 2);
            var lineText = text.Lines[lineIndex].ToString().Trim();
            if (lineText.Length == 0)
            {
                return declarationStartLine;
            }

            if (lineText.StartsWith("//", StringComparison.Ordinal))
            {
                var startLineIndex = lineIndex;
                while (startLineIndex > 0)
                {
                    var previous = text.Lines[startLineIndex - 1].ToString().Trim();
                    if (!previous.StartsWith("//", StringComparison.Ordinal))
                    {
                        break;
                    }

                    startLineIndex--;
                }

                return startLineIndex + 1;
            }

            if (lineText.EndsWith("*/", StringComparison.Ordinal))
            {
                var startLineIndex = lineIndex;
                while (startLineIndex >= 0)
                {
                    var current = text.Lines[startLineIndex].ToString();
                    if (current.IndexOf("/*", StringComparison.Ordinal) >= 0)
                    {
                        return startLineIndex + 1;
                    }

                    startLineIndex--;
                }
            }

            return declarationStartLine;
        }

        public async Task<ActiveDocumentContext> GetActiveDocumentContextAsync()
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();

            var dte = await package.GetServiceAsync(typeof(DTE)) as DTE;
            var activeDocument = dte?.ActiveDocument;
            if (activeDocument == null || string.IsNullOrWhiteSpace(activeDocument.FullName))
            {
                return null;
            }

            var context = new ActiveDocumentContext
            {
                FileName = Path.GetFileNameWithoutExtension(activeDocument.FullName)
            };

            try
            {
                var workspace = await GetWorkspaceAsync();
                var document = FindDocument(workspace, activeDocument.FullName);
                if (!string.IsNullOrWhiteSpace(document?.Project?.Name))
                {
                    context.ProjectName = document.Project.Name;
                }
            }
            catch
            {
            }

            if (string.IsNullOrWhiteSpace(context.ProjectName))
            {
                try
                {
                    context.ProjectName = activeDocument.ProjectItem?.ContainingProject?.Name ?? "";
                }
                catch
                {
                }
            }

            try
            {
                var workspace = await GetWorkspaceAsync();
                var document = FindDocument(workspace, activeDocument.FullName);
                var selection = activeDocument.Selection as TextSelection;
                if (document != null && selection != null)
                {
                    var text = await document.GetTextAsync();
                    var position = ToTextPosition(text, Math.Max(1, selection.ActivePoint.Line), Math.Max(1, selection.ActivePoint.LineCharOffset));
                    var semanticModel = await document.GetSemanticModelAsync();
                    var root = await document.GetSyntaxRootAsync();
                    var symbol = root == null || semanticModel == null ? null : GetNearestDeclaredSymbol(root, semanticModel, position);
                    var type = symbol as INamedTypeSymbol ?? symbol?.ContainingType;
                    if (type != null)
                    {
                        context.ClassName = CreateDisplayName(type);
                    }
                }
            }
            catch
            {
            }

            return context;
        }

        public async Task<ActiveSymbolReference> GetActiveSymbolReferenceAsync(string draggedText)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            var dte = await package.GetServiceAsync(typeof(DTE)) as DTE;
            var activeDocument = dte?.ActiveDocument;
            var selection = activeDocument?.Selection as TextSelection;
            if (activeDocument == null || selection == null || string.IsNullOrWhiteSpace(activeDocument.FullName)) return null;

            try
            {
                var workspace = await GetWorkspaceAsync();
                var document = FindDocument(workspace, activeDocument.FullName);
                if (document == null) return null;
                var text = await document.GetTextAsync();
                var root = await document.GetSyntaxRootAsync();
                var semanticModel = await document.GetSemanticModelAsync();
                if (root == null || semanticModel == null) return null;

                var point = selection.IsEmpty ? selection.ActivePoint : selection.TopPoint;
                var position = ToTextPosition(text, Math.Max(1, point.Line), Math.Max(1, point.LineCharOffset));
                var node = root.FindToken(position).Parent;
                var draggedIdentifier = NormalizeIdentifier(draggedText);
                ISymbol symbol = FindDraggedSymbol(semanticModel, root, position, draggedIdentifier);
                for (var current = node;
                     current != null && symbol == null && draggedIdentifier == null;
                     current = current.Parent)
                {
                    var info = semanticModel.GetSymbolInfo(current);
                    symbol = info.Symbol ?? info.CandidateSymbols.FirstOrDefault();
                    if (symbol == null) symbol = semanticModel.GetDeclaredSymbol(current);
                }
                if (symbol == null) return null;
                if (symbol is IAliasSymbol alias) symbol = alias.Target;
                return new ActiveSymbolReference
                {
                    Name = CreateDisplayName(symbol),
                    Symbol = symbol.ToDisplayString(StoredSymbolFormat),
                    Project = document.Project.Name ?? "",
                    Path = document.FilePath ?? ""
                };
            }
            catch { return null; }
        }

        private static ISymbol FindDraggedSymbol(
            SemanticModel semanticModel, SyntaxNode root, int position, string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;

            foreach (var token in root.DescendantTokens()
                         .Where(candidate => string.Equals(candidate.ValueText, name, StringComparison.Ordinal))
                         .OrderBy(candidate => Math.Abs(candidate.SpanStart - position)))
            {
                var current = token.Parent;
                while (current != null)
                {
                    var info = semanticModel.GetSymbolInfo(current);
                    var symbol = info.Symbol ?? info.CandidateSymbols.FirstOrDefault()
                                 ?? semanticModel.GetDeclaredSymbol(current);
                    if (symbol != null && string.Equals(symbol.Name, name, StringComparison.Ordinal))
                        return symbol is IAliasSymbol alias ? alias.Target : symbol;
                    if (current is MemberDeclarationSyntax || current is LocalFunctionStatementSyntax)
                        break;
                    current = current.Parent;
                }
            }

            var candidates = semanticModel.LookupSymbols(position, name: name)
                .Where(candidate => candidate != null && !(candidate is INamespaceSymbol))
                .ToArray();
            return candidates.FirstOrDefault(candidate => candidate.Locations.Any(location =>
                       location.IsInSource && location.SourceTree == root.SyntaxTree))
                   ?? candidates.FirstOrDefault();
        }

        private static string NormalizeIdentifier(string value)
        {
            var name = (value ?? string.Empty).Trim();
            if (name.StartsWith("@", StringComparison.Ordinal)) name = name.Substring(1);
            return IsIdentifier(name) ? name : null;
        }

        private static bool IsIdentifier(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || !(char.IsLetter(value[0]) || value[0] == '_'))
                return false;
            return value.Skip(1).All(character => char.IsLetterOrDigit(character) || character == '_');
        }

        public Task<bool> TryOpenBookmarkBySymbolAsync(DocumentItem item)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.Symbol))
            {
                return Task.FromResult(false);
            }

            return TryOpenStoredSymbolAsync(item.Symbol, item.Project, item.EditorState);
        }

        public Task<bool> TryOpenSymbolAsync(string symbol, string project)
        {
            return TryOpenStoredSymbolAsync(symbol, project, null);
        }

        private async Task<bool> TryOpenStoredSymbolAsync(
            string storedSymbol,
            string projectName,
            EditorState state)
        {
            try
            {
                var location = await FindStoredSymbolLocationAsync(storedSymbol, projectName);
                if (location == null) return false;
                var lineSpan = location.GetLineSpan();
                var anchorLine = lineSpan.StartLinePosition.Line + 1;
                await OpenFileAtAsync(location.SourceTree.FilePath, anchorLine,
                    lineSpan.StartLinePosition.Character + 1);
                if (state != null) await editorState.RestoreAsync(state, anchorLine);
                return true;
            }
            catch
            {
                return false;
            }
        }

        internal async Task<Location> FindStoredSymbolLocationAsync(string storedSymbol, string projectName)
        {
            if (string.IsNullOrWhiteSpace(storedSymbol))
            {
                return null;
            }

            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();

            try
            {
                var workspace = await GetWorkspaceAsync();
                if (workspace == null)
                {
                    return null;
                }

                var projects = workspace.CurrentSolution.Projects;
                if (!string.IsNullOrWhiteSpace(projectName))
                {
                    projects = projects.Where(p => string.Equals(p.Name, projectName, StringComparison.OrdinalIgnoreCase));
                }

                foreach (var project in projects)
                {
                    foreach (var document in project.Documents.Where(d => d.SupportsSyntaxTree))
                    {
                        var semanticModel = await document.GetSemanticModelAsync();
                        var root = await document.GetSyntaxRootAsync();
                        if (semanticModel == null || root == null)
                        {
                            continue;
                        }

                        var match = root.DescendantNodesAndSelf()
                            .Select(node => GetDeclaredSymbolForNode(node, semanticModel))
                            .Where(symbol => symbol != null)
                            .FirstOrDefault(symbol => IsSameStoredSymbol(symbol, storedSymbol))
                            ?? root.DescendantNodesAndSelf()
                                .Select(node => GetDeclaredSymbolForNode(node, semanticModel))
                                .OfType<INamespaceSymbol>()
                                .FirstOrDefault(symbol => IsNamespaceWithin(symbol, storedSymbol));

                        var location = match?.Locations.FirstOrDefault(x => x.IsInSource);
                        var sourcePath = location?.SourceTree?.FilePath;
                        if (location == null || string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
                        {
                            continue;
                        }

                        return location;
                    }
                }
            }
            catch
            {
            }

            return null;
        }

        internal async Task<IReadOnlyList<string>> FindNoteCodeNamesAsync(IReadOnlyList<string> names)
        {
            var byShortName = names.Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.Ordinal).Take(96).Select(ParseNoteCodeQuery)
                .Where(query => query != null).ToLookup(query => query.ShortName, StringComparer.Ordinal);
            if (byShortName.Count == 0) return Array.Empty<string>();
            var solution = (await GetWorkspaceAsync())?.CurrentSolution;
            if (solution == null) return Array.Empty<string>();
            var matches = new HashSet<string>(StringComparer.Ordinal);
            var symbols = await SymbolFinder.FindSourceDeclarationsAsync(solution, byShortName.Contains,
                SymbolFilter.TypeAndMember, package.DisposalToken);
            foreach (var symbol in symbols)
            {
                if (!symbol.Locations.Any(location => location.IsInSource)) continue;
                foreach (var query in byShortName[symbol.Name])
                    if (MatchesNoteName(symbol, query)) matches.Add(query.Text);
            }
            return matches.ToArray();
        }

        internal async Task<IReadOnlyList<NoteCodeTarget>> FindNoteCodeTargetsAsync(string name, string preferredProject)
        {
            var query = ParseNoteCodeQuery(name);
            if (query == null) return Array.Empty<NoteCodeTarget>();
            var solution = (await GetWorkspaceAsync())?.CurrentSolution;
            if (solution == null) return Array.Empty<NoteCodeTarget>();
            var symbols = await SymbolFinder.FindSourceDeclarationsAsync(solution, query.ShortName,
                false, SymbolFilter.TypeAndMember, package.DisposalToken);
            var candidates = new List<NoteCodeTarget>();
            foreach (var symbol in symbols.Where(symbol => MatchesNoteName(symbol, query)))
            {
                var display = symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);
                foreach (var location in symbol.Locations.Where(location => location.IsInSource))
                {
                    var document = solution.GetDocument(location.SourceTree);
                    var path = document?.FilePath;
                    if (string.IsNullOrEmpty(path) || !File.Exists(path)) continue;
                    var position = location.GetLineSpan().StartLinePosition;
                    candidates.Add(new NoteCodeTarget
                    {
                        ProjectId = document.Project.Id.Id.ToString(), Project = document.Project.Name,
                        Symbol = display, DeclarationId = symbol.GetDocumentationCommentId() ?? display, Path = path,
                        Line = position.Line + 1, Column = position.Character + 1
                    });
                }
            }
            return candidates.GroupBy(item => new { item.ProjectId, item.Path, item.Line, item.Column })
                .Select(group => group.First())
                .OrderByDescending(item => string.Equals(item.Project, preferredProject, StringComparison.OrdinalIgnoreCase))
                .ThenBy(item => item.Project).ThenBy(item => item.Path).ThenBy(item => item.Line).ThenBy(item => item.Column)
                .ToArray();
        }

        private sealed class NoteCodeQuery
        {
            public string Text { get; set; }
            public string Name { get; set; }
            public string ShortName => Name.Substring(Name.LastIndexOf('.') + 1);
            public int? Arity { get; set; }
            public string[] ParameterTypes { get; set; }
        }

        private static NoteCodeQuery ParseNoteCodeQuery(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var value = text.Trim();
            var parameterStart = value.IndexOf('(');
            var name = parameterStart < 0 ? value : value.Substring(0, parameterStart);
            var syntax = SyntaxFactory.ParseName(name);
            if (syntax.ContainsDiagnostics) return null;
            var member = syntax is QualifiedNameSyntax qualified ? qualified.Right : syntax;
            var generic = member as GenericNameSyntax;
            var query = new NoteCodeQuery
            {
                Text = text,
                Name = generic == null ? name : name.Substring(0, name.IndexOf('<')),
                Arity = generic?.Arity
            };
            if (parameterStart < 0) return query;
            if (!value.EndsWith(")", StringComparison.Ordinal)) return null;
            var parameters = value.Substring(parameterStart + 1, value.Length - parameterStart - 2);
            query.ParameterTypes = ParseNoteParameterTypes(parameters);
            return query.ParameterTypes == null ? null : query;
        }

        private static string[] ParseNoteParameterTypes(string parameters)
        {
            if (string.IsNullOrWhiteSpace(parameters)) return Array.Empty<string>();
            var types = new List<string>();
            var start = 0;
            var depth = 0;
            for (var index = 0; index <= parameters.Length; index++)
            {
                var character = index < parameters.Length ? parameters[index] : ',';
                if (character == '<' || character == '(' || character == '[') depth++;
                if (character == '>' || character == ')' || character == ']') depth--;
                if (character != ',' || depth != 0) continue;
                var type = parameters.Substring(start, index - start).Trim();
                if (string.IsNullOrEmpty(type) || SyntaxFactory.ParseTypeName(type).ContainsDiagnostics) return null;
                types.Add(CompactTypeName(type));
                start = index + 1;
            }
            return depth == 0 ? types.ToArray() : null;
        }

        private static string CompactTypeName(string value)
            => Regex.Replace(value, @"\s+", "").Replace("global::", "");

        private static bool MatchesNoteName(ISymbol symbol, NoteCodeQuery query)
        {
            if (symbol.Name != query.Name)
            {
                var qualified = symbol.ToDisplayString(NoteSymbolFormat);
                if (qualified != query.Name && !qualified.EndsWith("." + query.Name, StringComparison.Ordinal))
                    return false;
            }

            var method = symbol as IMethodSymbol;
            if (query.Arity.HasValue &&
                query.Arity != (method?.Arity ?? (symbol as INamedTypeSymbol)?.Arity)) return false;
            var parameters = query.ParameterTypes;
            if (parameters == null) return true;
            if (method == null || method.Parameters.Length != parameters.Length) return false;
            for (var index = 0; index < parameters.Length; index++)
            {
                var type = method.Parameters[index].Type;
                var shortType = CompactTypeName(type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat));
                var fullType = CompactTypeName(type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat
                    .WithMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.None)));
                if (parameters[index] != shortType && parameters[index] != fullType) return false;
            }
            return true;
        }

        public async Task OpenFileAtAsync(string fullPath, int line, int column)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            var dte = await package.GetServiceAsync(typeof(DTE)) as DTE;
            dte.ItemOperations.OpenFile(fullPath);
            var selection = dte.ActiveDocument?.Selection as TextSelection;
            selection?.MoveToLineAndOffset(Math.Max(1, line), Math.Max(1, column), false);
        }

        public Task RestoreEditorStateAsync(DocumentItem item, int anchorLine)
        {
            return editorState.RestoreAsync(item?.EditorState, anchorLine);
        }

        public async Task<string> GetLivePreviewAsync(
            string fullPath,
            int line,
            int column,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var workspace = await GetWorkspaceAsync();
                var document = FindDocument(workspace, fullPath);
                if (document != null)
                {
                    var text = await document.GetTextAsync(cancellationToken);
                    var declarationStartLine = Math.Max(1, line);
                    var declarationEndLine = declarationStartLine + 19;
                    var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
                    var root = await document.GetSyntaxRootAsync(cancellationToken);
                    if (semanticModel != null && root != null)
                    {
                        var position = ToTextPosition(text, line, column);
                        var symbol = GetNearestDeclaredSymbol(root, semanticModel, position);
                        var syntaxReference = symbol?.DeclaringSyntaxReferences.FirstOrDefault();
                        if (syntaxReference != null)
                        {
                            var declaration = await syntaxReference.GetSyntaxAsync(cancellationToken);
                            var declarationSpan = declaration.GetLocation().GetLineSpan();
                            declarationStartLine = declarationSpan.StartLinePosition.Line + 1;
                            declarationEndLine = declarationSpan.EndLinePosition.Line + 1;
                        }
                    }

                    var previewStartLine = GetAttachedCommentStartLine(text, declarationStartLine);
                    var previewEndLine = Math.Min(declarationEndLine, previewStartLine + 19);
                    return GetLineRangeText(text, previewStartLine, previewEndLine);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
            }

            return await ReadFilePreviewAsync(fullPath, line, cancellationToken);
        }

        private async Task<VisualStudioWorkspace> GetWorkspaceAsync()
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            var componentModel = await package.GetServiceAsync(typeof(SComponentModel)) as IComponentModel;
            return componentModel?.GetService<VisualStudioWorkspace>();
        }

        private static Microsoft.CodeAnalysis.Document FindDocument(VisualStudioWorkspace workspace, string fullPath)
        {
            if (workspace == null || string.IsNullOrWhiteSpace(fullPath))
            {
                return null;
            }

            return workspace.CurrentSolution.Projects
                .SelectMany(project => project.Documents)
                .FirstOrDefault(document => string.Equals(document.FilePath, fullPath, StringComparison.OrdinalIgnoreCase));
        }

        private static int ToTextPosition(SourceText text, int oneBasedLine, int oneBasedColumn)
        {
            if (text == null || text.Lines.Count == 0)
            {
                return 0;
            }

            var lineIndex = Math.Max(0, Math.Min(text.Lines.Count - 1, oneBasedLine - 1));
            var line = text.Lines[lineIndex];
            var columnIndex = Math.Max(0, Math.Min(Math.Max(0, line.Span.Length), oneBasedColumn - 1));
            return line.Start + columnIndex;
        }

        private static string GetLineRangeText(SourceText text, int oneBasedStartLine, int oneBasedEndLine)
        {
            if (text == null || text.Lines.Count == 0)
            {
                return string.Empty;
            }

            var startLine = Math.Max(0, Math.Min(text.Lines.Count - 1, oneBasedStartLine - 1));
            var endLine = Math.Max(startLine, Math.Min(text.Lines.Count - 1, oneBasedEndLine - 1));
            var start = text.Lines[startLine].Start;
            var end = text.Lines[endLine].End;
            return text.ToString(TextSpan.FromBounds(start, end));
        }

        private static Task<string> ReadFilePreviewAsync(
            string fullPath,
            int oneBasedLine,
            CancellationToken cancellationToken)
        {
            return Task.Run(() =>
            {
                if (string.IsNullOrWhiteSpace(fullPath) || !File.Exists(fullPath))
                {
                    return string.Empty;
                }

                var targetIndex = Math.Max(0, oneBasedLine - 1);
                var endIndex = targetIndex + 19;
                var lines = new System.Collections.Generic.List<string>();
                using (var reader = File.OpenText(fullPath))
                {
                    while (!reader.EndOfStream && lines.Count <= endIndex)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        lines.Add(reader.ReadLine() ?? string.Empty);
                    }
                }

                if (lines.Count == 0 || targetIndex >= lines.Count)
                {
                    return string.Empty;
                }

                var startIndex = GetAttachedCommentStartIndex(lines, targetIndex);
                var count = Math.Min(lines.Count - startIndex, endIndex - startIndex + 1);
                return string.Join(Environment.NewLine, lines.Skip(startIndex).Take(count));
            }, cancellationToken);
        }

        private static int GetAttachedCommentStartIndex(
            System.Collections.Generic.IReadOnlyList<string> lines,
            int declarationIndex)
        {
            if (lines == null || declarationIndex <= 0 || declarationIndex > lines.Count - 1)
            {
                return declarationIndex;
            }

            var lineIndex = declarationIndex - 1;
            var lineText = lines[lineIndex].Trim();
            if (lineText.StartsWith("//", StringComparison.Ordinal))
            {
                while (lineIndex > 0 && lines[lineIndex - 1].Trim().StartsWith("//", StringComparison.Ordinal))
                {
                    lineIndex--;
                }

                return lineIndex;
            }

            if (lineText.EndsWith("*/", StringComparison.Ordinal))
            {
                while (lineIndex >= 0)
                {
                    if (lines[lineIndex].IndexOf("/*", StringComparison.Ordinal) >= 0)
                    {
                        return lineIndex;
                    }

                    lineIndex--;
                }
            }

            return declarationIndex;
        }

        private static ISymbol GetNearestDeclaredSymbol(SyntaxNode root, SemanticModel semanticModel, int position)
        {
            var token = root.FindToken(position);
            var node = token.Parent;
            if (node == null)
            {
                return null;
            }

            foreach (var current in node.AncestorsAndSelf())
            {
                var symbol = GetDeclaredSymbolForNode(current, semanticModel);
                if (symbol != null)
                {
                    return symbol;
                }
            }

            return null;
        }

        private static ISymbol GetDeclaredSymbolForNode(SyntaxNode node, SemanticModel semanticModel)
        {
            switch (node)
            {
                case MethodDeclarationSyntax method:
                    return semanticModel.GetDeclaredSymbol(method);
                case ConstructorDeclarationSyntax constructor:
                    return semanticModel.GetDeclaredSymbol(constructor);
                case PropertyDeclarationSyntax property:
                    return semanticModel.GetDeclaredSymbol(property);
                case IndexerDeclarationSyntax indexer:
                    return semanticModel.GetDeclaredSymbol(indexer);
                case EventDeclarationSyntax eventDeclaration:
                    return semanticModel.GetDeclaredSymbol(eventDeclaration);
                case VariableDeclaratorSyntax variable when variable.Parent?.Parent is FieldDeclarationSyntax:
                    return semanticModel.GetDeclaredSymbol(variable);
                case NamespaceDeclarationSyntax namespaceDeclaration:
                    return semanticModel.GetDeclaredSymbol(namespaceDeclaration);
                case FileScopedNamespaceDeclarationSyntax fileScopedNamespace:
                    return semanticModel.GetDeclaredSymbol(fileScopedNamespace);
                case ClassDeclarationSyntax classDeclaration:
                    return semanticModel.GetDeclaredSymbol(classDeclaration);
                case StructDeclarationSyntax structDeclaration:
                    return semanticModel.GetDeclaredSymbol(structDeclaration);
                case InterfaceDeclarationSyntax interfaceDeclaration:
                    return semanticModel.GetDeclaredSymbol(interfaceDeclaration);
                case EnumDeclarationSyntax enumDeclaration:
                    return semanticModel.GetDeclaredSymbol(enumDeclaration);
                case DelegateDeclarationSyntax delegateDeclaration:
                    return semanticModel.GetDeclaredSymbol(delegateDeclaration);
                default:
                    return null;
            }
        }

        private static bool IsSameStoredSymbol(ISymbol symbol, string storedSymbol)
        {
            if (symbol == null || string.IsNullOrWhiteSpace(storedSymbol))
            {
                return false;
            }

            return string.Equals(symbol.ToDisplayString(StoredSymbolFormat), storedSymbol, StringComparison.Ordinal)
                || string.Equals(symbol.ToDisplayString(LegacyStoredSymbolFormat), storedSymbol, StringComparison.Ordinal);
        }

        private static bool IsNamespaceWithin(INamespaceSymbol symbol, string storedSymbol)
        {
            if (symbol == null || string.IsNullOrWhiteSpace(storedSymbol))
            {
                return false;
            }

            var fullName = symbol.ToDisplayString();
            return fullName.StartsWith(storedSymbol + ".", StringComparison.Ordinal);
        }

        private static string CreateDisplayName(ISymbol symbol)
        {
            if (symbol == null)
            {
                return "Bookmark";
            }

            if (symbol is IMethodSymbol method && method.MethodKind == MethodKind.Constructor)
            {
                var typeName = method.ContainingType?.ToDisplayString(BookmarkNameFormat);
                return string.IsNullOrWhiteSpace(typeName) ? method.Name : $"{typeName}.{method.ContainingType.Name}";
            }

            return symbol.ToDisplayString(BookmarkNameFormat);
        }

        private static string GetFallbackName(EnvDTE.Document document, TextSelection selection, int line)
        {
            try
            {
                if (selection != null && !selection.IsEmpty && !string.IsNullOrWhiteSpace(selection.Text))
                {
                    return selection.Text.Trim().Replace("\r", " ").Replace("\n", " ");
                }

                var editPoint = selection.ActivePoint.CreateEditPoint();
                editPoint.StartOfLine();
                var end = editPoint.CreateEditPoint();
                end.EndOfLine();
                var text = editPoint.GetText(end).Trim();
                if (!string.IsNullOrWhiteSpace(text))
                {
                    return text.Length > 80 ? text.Substring(0, 80) : text;
                }
            }
            catch
            {
            }

            return $"{Path.GetFileName(document.FullName)}:{line}";
        }
    }
}
