using System.Text.Json;

namespace Taller.Core;

internal static class JsonFiles
{
    /// <summary>Los JSON de configuración de .NET admiten comentarios y comas finales.</summary>
    public static readonly JsonDocumentOptions Tolerant = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };
}
