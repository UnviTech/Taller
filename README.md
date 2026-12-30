<div align="center">

<img src="taller.svg" alt="Logo de Taller" width="128">

# Taller

**Una sola ventana para lo que se usa a diario al programar en .NET con SQL Server en Docker.**<br>
Hecha para Omarchy.

<p>
  <a href="https://dotnet.microsoft.com"><img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-512BD4?style=flat-square&labelColor=1e1e2e&logo=dotnet&logoColor=white"></a>
  <a href="https://avaloniaui.net"><img alt="Avalonia 12.2.2" src="https://img.shields.io/badge/Avalonia-12.2.2-8B44AC?style=flat-square&labelColor=1e1e2e&logo=avaloniaui&logoColor=white"></a>
  <a href="https://www.nuget.org/packages/CommunityToolkit.Mvvm/8.4.2"><img alt="CommunityToolkit.Mvvm 8.4.2" src="https://img.shields.io/badge/MVVM_Toolkit-8.4.2-5C2D91?style=flat-square&labelColor=1e1e2e&logo=nuget&logoColor=white"></a>
  <a href="https://xunit.net"><img alt="xUnit 4.0.4" src="https://img.shields.io/badge/xUnit_v3-4.0.4-3FA037?style=flat-square&labelColor=1e1e2e"></a>
  <br>
  <a href="https://www.microsoft.com/sql-server"><img alt="SQL Server 2025" src="https://img.shields.io/badge/SQL_Server-2025-CC2927?style=flat-square&labelColor=1e1e2e"></a>
  <a href="https://www.docker.com"><img alt="Docker" src="https://img.shields.io/badge/Docker-necesario-2496ED?style=flat-square&labelColor=1e1e2e&logo=docker&logoColor=white"></a>
  <a href="https://learn.microsoft.com/ef/core/cli/dotnet"><img alt="EF Core: dotnet-ef" src="https://img.shields.io/badge/EF_Core-dotnet--ef-512BD4?style=flat-square&labelColor=1e1e2e&logo=dotnet&logoColor=white"></a>
  <a href="https://omarchy.org"><img alt="Omarchy, Linux x64" src="https://img.shields.io/badge/Omarchy-Linux_x64-89B4FA?style=flat-square&labelColor=1e1e2e&logo=omarchy&logoColor=white"></a>
</p>

[Instalar](#instalar) · [Archivos](#dónde-guarda-cada-cosa) · [Protección de datos](#cómo-protege-los-datos) · [Límites](#límites-conocidos) · [Depurar](#depurar-en-rider) · [Tests](#tests)

</div>

---

## Qué hace

| Pestaña | Atajo | Qué hace |
|---|:---:|---|
| 🗄️ **SQL Server** | <kbd>Ctrl</kbd>+<kbd>1</kbd> | Estado del contenedor. Arrancarlo, pararlo y reiniciarlo. |
| 🚀 **Proyectos** | <kbd>Ctrl</kbd>+<kbd>2</kbd> | Arrancar y parar los proyectos de una solución, en modo normal o recargando al guardar, y abrirlos en el navegador. |
| 📜 **Logs** | <kbd>Ctrl</kbd>+<kbd>3</kbd> | Log en directo de SQL Server y de cada proyecto. <kbd>Ctrl</kbd>+<kbd>F</kbd> busca, <kbd>Ctrl</kbd>+<kbd>C</kbd> copia las líneas elegidas. |
| 💾 **Copias** | <kbd>Ctrl</kbd>+<kbd>4</kbd> | Crear, comprobar y restaurar copias de la base de datos. |
| 🧬 **Migraciones** | <kbd>Ctrl</kbd>+<kbd>5</kbd> | Ver las migraciones de EF Core y aplicar las pendientes. |

<kbd>F5</kbd> actualiza el estado de SQL Server. La ventana usa los colores del tema de Omarchy y cambia con él.

## Instalar

| Hace falta | Para qué |
|---|---|
| Docker | SQL Server |
| SDK de .NET 10, con mise | Compilar Taller y tus proyectos |
| `dotnet tool install --global dotnet-ef` | Solo para las migraciones |

```bash
./instalar.sh
```

No usa `sudo`. Después se abre desde el menú, con <kbd>Win</kbd>+<kbd>Espacio</kbd>. Para actualizarla, ejecuta lo mismo otra vez.

Para desinstalarla:

```bash
./instalar.sh --quitar
```

Desinstalar no borra las copias ni los ajustes.

## Dónde guarda cada cosa

| Qué | Dónde |
|---|---|
| Copias de las bases | `~/Copias-SQL` |
| Ajustes: contenedor, última solución, modos y proyectos de EF | `~/.config/taller/ajustes.json` |
| La app instalada | `~/.local/share/taller`, con un enlace en `~/.local/bin/taller` |
| Acceso del menú e icono | `~/.local/share/applications/taller.desktop` y `~/.local/share/icons/hicolor/scalable/apps/taller.svg` |

> [!IMPORTANT]
> **La contraseña no se guarda en ningún sitio.** Se lee cada vez de los user secrets o de `appsettings` del proyecto, y se tapa con `***` si aparece en un log.

## Cómo protege los datos

Así se restaura una copia sobre una base que ya existe:

```mermaid
flowchart LR
    A[Comprobar<br>la copia] -->|correcta| B[Copia automática<br>del estado actual]
    B -->|guardada| C[Restaurar]
    C -->|bien| D([Base restaurada])
    C -->|falla| E([Se recupera el<br>estado anterior])
    A -->|dañada| F([No se toca nada])
    B -->|falla| F
```

- Las copias y restauraciones solo se permiten en bases de este equipo, nunca en las del sistema.
- Una copia no se da por buena hasta que SQL Server la comprueba. Antes de restaurarla se vuelve a comprobar.
- Antes de restaurar o de migrar una base local se guarda una copia automática. Si falla, no se sigue.
- Si una restauración se rompe a medias, se recupera el estado anterior con esa copia.
- Las copias no se borran solas. Bórralas a mano cuando sobren, con «Abrir carpeta».

## Límites conocidos

- Una base averiada que ya no se puede copiar tampoco se puede restaurar desde Taller, porque falla la copia previa.
- Migraciones: un solo `DbContext` por proyecto. En servidores que no son este equipo se pueden aplicar, pero sin copia previa; la pregunta lo avisa.
- «Consultar» compila el proyecto de inicio y ejecuta su `Program.cs` hasta `Build()`: así funciona `dotnet ef`.
- Aplicar migraciones ejecuta también el `UseSeeding` del proyecto, si lo tiene.
- Si Taller se cierra dejando proyectos en marcha, al volver los verá como «Abierto fuera de Taller» y no podrá pararlos.

## Depurar en Rider

1. Abre `Taller.slnx`.
2. Elige la configuración `Taller.App` y pulsa Depurar.

La vista previa de los `.axaml` necesita el plugin **AvaloniaRider**. Los errores de Avalonia salen en la ventana de depuración.

Para no mezclar tus ajustes con los de las pruebas, añade a la configuración la variable `XDG_CONFIG_HOME` con otra carpeta. Esa carpeta necesita un enlace a `~/.config/mise`, o `dotnet` no encontrará el SDK.

> [!NOTE]
> Taller funciona sobre XWayland. El modo nativo de Wayland se activa con `TALLER_WAYLAND=1`, pero en Avalonia 12.2.2 aún falla con las tildes y al pegar texto.

## Tests

```bash
dotnet test --solution Taller.slnx
```

No necesitan Docker ni SQL Server.

---

<div align="center">

<img src="taller.svg" alt="" width="32">

**Taller** · Hecho por Unai con .NET y Avalonia, para Omarchy · [Todos los derechos reservados](LICENSE.txt)

[Volver arriba](#taller)

</div>
