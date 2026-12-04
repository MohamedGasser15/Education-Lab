using Ganss.Xss;

namespace EduLab_MVC.Common
{
    /// <summary>
    /// Sanitizes rich-text HTML content (such as course descriptions) while preserving safe formatting tags.
    /// </summary>
    public static class HtmlSanitizerHelper
    {
        private static readonly HtmlSanitizer Sanitizer = CreateSanitizer();

        private static HtmlSanitizer CreateSanitizer()
        {
            var sanitizer = new HtmlSanitizer();
            sanitizer.AllowedSchemes.Clear();
            sanitizer.AllowedSchemes.Add("http");
            sanitizer.AllowedSchemes.Add("https");
            sanitizer.AllowedSchemes.Add("mailto");

            // Allow common rich-text formatting tags while blocking script/iframe/object/svg/form/style
            var safeTags = new[]
            {
                "p", "br", "hr", "blockquote", "pre", "code",
                "strong", "b", "em", "i", "u", "s", "sub", "sup",
                "h1", "h2", "h3", "h4", "h5", "h6",
                "ul", "ol", "li", "a", "span", "div", "table", "thead", "tbody", "tr", "th", "td"
            };
            sanitizer.AllowedTags.Clear();
            foreach (var tag in safeTags)
            {
                sanitizer.AllowedTags.Add(tag);
            }

            sanitizer.AllowedAttributes.Clear();
            sanitizer.AllowedAttributes.Add("href");
            sanitizer.AllowedAttributes.Add("title");
            sanitizer.AllowedAttributes.Add("target");
            sanitizer.AllowedAttributes.Add("rel");
            sanitizer.AllowedAttributes.Add("class");

            return sanitizer;
        }

        public static string Sanitize(string? html)
        {
            if (string.IsNullOrWhiteSpace(html))
                return string.Empty;

            return Sanitizer.Sanitize(html);
        }
    }
}
