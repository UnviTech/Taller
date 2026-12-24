using Avalonia.Data.Converters;
using Taller.Core.Logs;

namespace Taller.App.ViewModels;

/// <summary>Un convertidor adapta un valor para la vista; en Blazor sería una expresión en el propio marcado.</summary>
public static class LevelConverters
{
    public static readonly IValueConverter IsError = new FuncValueConverter<LogLevel, bool>(x => x == LogLevel.Error);
    public static readonly IValueConverter IsWarning = new FuncValueConverter<LogLevel, bool>(x => x == LogLevel.Warning);
}
