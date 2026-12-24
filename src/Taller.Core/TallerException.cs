namespace Taller.Core;

/// <summary>
/// Error que se puede enseñar tal cual: explica qué ha pasado y qué se puede hacer.
/// Quien la lance nunca debe incluir en el mensaje valores de los secretos.
/// </summary>
public class TallerException(string problem, string advice, Exception? inner = null)
    : Exception($"{problem} {advice}", inner)
{
    public string Problem { get; } = problem;
    public string Advice { get; } = advice;
}
