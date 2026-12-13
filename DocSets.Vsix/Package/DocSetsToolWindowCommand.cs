using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using System;
using System.ComponentModel.Design;
using System.Threading.Tasks;
using Task = System.Threading.Tasks.Task;

namespace DocSets
{
    /// <summary>
    /// Command handler
    /// </summary>
    internal sealed class DocSetsToolWindowCommand
    {
        /// <summary>
        /// Command ID.
        /// </summary>
        public const int CommandId = 0x0100;
        public const int AddBookmarkFromEditorCommandId = 0x0101;
        public const int FindBookmarkFromEditorCommandId = 0x0102;
        public const int CopyLinkFromEditorCommandId = 0x0103;
        public const int CopyFileLinkFromEditorCommandId = 0x0104;

        /// <summary>
        /// Command menu group (command set GUID).
        /// </summary>
        public static readonly Guid CommandSet = new Guid("b7b7b426-13b2-4c12-80a8-f369fa487757");

        /// <summary>
        /// VS Package that provides this command, not null.
        /// </summary>
        private readonly AsyncPackage package;

        /// <summary>
        /// Initializes a new instance of the <see cref="DocSetsToolWindowCommand"/> class.
        /// Adds our command handlers for menu (commands must exist in the command table file)
        /// </summary>
        /// <param name="package">Owner package, not null.</param>
        /// <param name="commandService">Command service to add command to, not null.</param>
        private DocSetsToolWindowCommand(AsyncPackage package, OleMenuCommandService commandService)
        {
            this.package = package ?? throw new ArgumentNullException(nameof(package));
            commandService = commandService ?? throw new ArgumentNullException(nameof(commandService));

            var menuCommandID = new CommandID(CommandSet, CommandId);
            var menuItem = new MenuCommand(this.Execute, menuCommandID);
            commandService.AddCommand(menuItem);

            var addBookmarkCommandId = new CommandID(CommandSet, AddBookmarkFromEditorCommandId);
            var addBookmarkItem = new MenuCommand(this.ExecuteAddBookmarkFromEditor, addBookmarkCommandId);
            commandService.AddCommand(addBookmarkItem);

            var findBookmarkCommandId = new CommandID(CommandSet, FindBookmarkFromEditorCommandId);
            var findBookmarkItem = new MenuCommand(this.ExecuteFindBookmarkFromEditor, findBookmarkCommandId);
            commandService.AddCommand(findBookmarkItem);

            var copyLinkCommandId = new CommandID(CommandSet, CopyLinkFromEditorCommandId);
            commandService.AddCommand(new MenuCommand(ExecuteCopyLinkFromEditor, copyLinkCommandId));
            var copyFileLinkCommandId = new CommandID(CommandSet, CopyFileLinkFromEditorCommandId);
            commandService.AddCommand(new MenuCommand(ExecuteCopyLinkFromEditor, copyFileLinkCommandId));
        }

        /// <summary>
        /// Gets the instance of the command.
        /// </summary>
        public static DocSetsToolWindowCommand Instance
        {
            get;
            private set;
        }

        /// <summary>
        /// Initializes the singleton instance of the command.
        /// </summary>
        /// <param name="package">Owner package, not null.</param>
        public static async Task InitializeAsync(AsyncPackage package)
        {
            // Switch to the main thread - the call to AddCommand in DocSetsToolWindowCommand's constructor requires
            // the UI thread.
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(package.DisposalToken);

            OleMenuCommandService commandService = await package.GetServiceAsync(typeof(IMenuCommandService)) as OleMenuCommandService;
            Instance = new DocSetsToolWindowCommand(package, commandService);
        }

        /// <summary>
        /// Shows the tool window when the menu item is clicked.
        /// </summary>
        /// <param name="sender">The event sender.</param>
        /// <param name="e">The event args.</param>
        private void Execute(object sender, EventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            ShowToolWindow();
        }

        private void ExecuteAddBookmarkFromEditor(object sender, EventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            package.JoinableTaskFactory.RunAsync(async delegate
            {
                await package.JoinableTaskFactory.SwitchToMainThreadAsync(package.DisposalToken);

                var window = ShowToolWindow();
                if (window?.Content is DocSetsWinFormsHostControl host)
                {
                    await host.AddBookmarkFromEditorAsync();
                }
            });
        }

        private void ExecuteFindBookmarkFromEditor(object sender, EventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            package.JoinableTaskFactory.RunAsync(async delegate
            {
                await package.JoinableTaskFactory.SwitchToMainThreadAsync(package.DisposalToken);

                var window = ShowToolWindow();
                if (window?.Content is DocSetsWinFormsHostControl host)
                {
                    await host.FindBookmarksFromEditorAsync();
                }
            });
        }

        private void ExecuteCopyLinkFromEditor(object sender, EventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var fileOnly = sender is MenuCommand command && command.CommandID.ID == CopyFileLinkFromEditorCommandId;

            _ = package.JoinableTaskFactory.RunAsync(async delegate
            {
                try
                {
                    await package.JoinableTaskFactory.SwitchToMainThreadAsync(package.DisposalToken);
                    var window = package.FindToolWindow(typeof(DocSetsToolWindow), 0, true);
                    if (window?.Content is DocSetsWinFormsHostControl host)
                        await host.CopyLinkFromEditorAsync(fileOnly);
                }
                catch (Exception exception)
                {
                    DocSetsLog.Current.Error("Links", "Не удалось скопировать ссылку из редактора.", exception);
                }
            });
        }

        private DocSetsToolWindow ShowToolWindow()
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            // Get the instance number 0 of this tool window. This window is single instance so this instance
            // is actually the only one.
            // The last flag is set to true so that if the tool window does not exists it will be created.
            ToolWindowPane window = this.package.FindToolWindow(typeof(DocSetsToolWindow), 0, true);
            if ((null == window) || (null == window.Frame))
            {
                throw new NotSupportedException("Cannot create tool window");
            }

            IVsWindowFrame windowFrame = (IVsWindowFrame)window.Frame;
            Microsoft.VisualStudio.ErrorHandler.ThrowOnFailure(windowFrame.Show());
            return window as DocSetsToolWindow;
        }
    }
}
