using System.Collections.Generic;
using System.Threading.Tasks;

namespace DocSets
{
    public interface INoteCodeNavigationService
    {
        Task<IReadOnlyList<string>> FindNoteCodeNamesAsync(IReadOnlyList<string> names);
        Task<IReadOnlyList<NoteCodeTarget>> FindNoteCodeTargetsAsync(string name, string preferredProject);
        Task<bool> OpenNoteCodeTargetAsync(string name, NoteCodeTarget target);
    }

    public sealed class NoteCodeTarget
    {
        public string ProjectId { get; set; }
        public string Project { get; set; }
        public string Symbol { get; set; }
        public string DeclarationId { get; set; }
        public string Path { get; set; }
        public int Line { get; set; }
        public int Column { get; set; }
    }
}
