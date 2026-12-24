# Taller

Una sola ventana para lo que se usa a diario al programar en .NET con SQL Server en Docker. Hecha para Omarchy.

| Pestaña | Qué hace |
|---|---|
| **SQL Server** (Ctrl+1) | Estado del contenedor. Arrancarlo, pararlo y reiniciarlo. |
| **Proyectos** (Ctrl+2) | Arrancar y parar los proyectos de una solución, en modo normal o recargando al guardar, y abrirlos en el navegador. |
| **Logs** (Ctrl+3) | Log en directo de SQL Server y de cada proyecto. Ctrl+F busca, Ctrl+C copia las líneas elegidas. |
| **Copias** (Ctrl+4) | Crear, comprobar y restaurar copias de la base de datos. |
| **Migraciones** (Ctrl+5) | Ver las migraciones de EF Core y aplicar las pendientes. |

F5 actualiza el estado de SQL Server. La ventana usa los colores del tema de Omarchy y cambia con él.

## Instalar

Hace falta Docker, el SDK de .NET 10 (con mise) y, para las migraciones, `dotnet tool install --global dotnet-ef`.

```bash
./instalar.sh
```

No usa `sudo`. Después se abre desde el menú, con Win + Espacio. Para actualizarla, ejecuta lo mismo otra vez.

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

**La contraseña no se guarda en ningún sitio.** Se lee cada vez de los user secrets o de `appsettings` del proyecto, y se tapa con `***` si aparece en un log.

## Cómo protege los datos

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

Taller funciona sobre XWayland. El modo nativo de Wayland se activa con `TALLER_WAYLAND=1`, pero en Avalonia 12.2.2 aún falla con las tildes y al pegar texto.

## Tests

```bash
dotnet test --solution Taller.slnx
```

No necesitan Docker ni SQL Server.
