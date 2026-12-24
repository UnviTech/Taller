namespace Taller.Core.Sql;

public enum ContainerState
{
    NoDocker,
    Missing,
    Stopped,
    Starting,
    Ready,
}

/// <param name="Detail">Qué pasa y qué se puede hacer, para enseñarlo tal cual.</param>
/// <param name="Address">Dirección publicada en este equipo, solo si está en marcha.</param>
public sealed record ContainerStatus(ContainerState State, string Detail, string? Address = null);
