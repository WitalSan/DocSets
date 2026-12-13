using System.IO;
using System.Net;

namespace DocSets
{
    public static class AttachmentMarkup
    {
        public static string Build(string reference, string name)
        {
            var extension = Path.GetExtension(name)?.TrimStart('.').ToUpperInvariant();
            var type = string.IsNullOrWhiteSpace(extension) ? "FILE" : extension;
            return "<span class=\"docsets-attachment\" data-docsets-attachment=\"" +
                WebUtility.HtmlEncode(reference) + "\" data-docsets-attachment-name=\"" +
                WebUtility.HtmlEncode(name) + "\" contenteditable=\"false\" title=\"" +
                WebUtility.HtmlEncode("Двойной щелчок — открыть " + name) +
                "\"><span class=\"docsets-attachment-icon\">&#128196;</span>" +
                "<span class=\"docsets-attachment-type\">" + WebUtility.HtmlEncode(type) +
                "</span><span class=\"docsets-attachment-name\">" + WebUtility.HtmlEncode(name) +
                "</span></span>";
        }
    }
}
