using System.Threading.Tasks;

namespace DocSets
{
    /// <summary>
    /// Переход к файлам и символам во внешней среде.
    /// </summary>
    public interface INavigationService
    {
        Task<bool> OpenBookmarkAsync(DocumentItem item);
        Task<bool> OpenFileAsync(DocumentItem file);
        Task<bool> OpenSymbolAsync(string symbol, string project);
        Task OpenUrlAsync(string url);
    }

    public interface ISymbolFileResolver
    {
        Task<string> FindSymbolFileAsync(string symbol, string project);
    }
}
