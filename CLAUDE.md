# Taller

App de escritorio (Avalonia 12, .NET 10) para Omarchy: SQL Server en Docker, proyectos .NET, logs, copias y migraciones de EF Core. Qué hace y dónde guarda las cosas: `README.md`.

Unai la mantiene: sabe C# y Blazor, no Avalonia ni XAML. Se le habla en español. La interfaz, los comentarios y la documentación van en español; los identificadores, en inglés.

## Reglas que no se pueden saltar

1. **No modificar nada dentro de `~/RiderProjects/Unova`.** Solo leer, compilar y ejecutar. `~/Projects/Recado`, solo leer.
2. **No hacer pruebas con `UnovaDEV`.** Para copias, restauraciones y migraciones, una base `TallerPruebas` y una solución de ejemplo fuera de Unova. Se borran al terminar.
3. **No borrar ni recrear** el contenedor `mssql` ni el volumen `mssql-data`. Pararlo, arrancarlo o reiniciarlo para probar, solo avisando antes.
4. **No mostrar nunca la contraseña**: ni en la terminal, ni en logs, ni en errores, ni en archivos. Tampoco pedirla por el chat.
5. No usar `sudo` ni instalar paquetes del sistema sin preguntar.
6. No arrancar `Unova.API`: al iniciarse escribe en `UnovaDEV` (caduca reservas). Lo hace Unai.

## Forma de trabajar

- Un commit local por cada cambio, en español. No subir nada a GitHub sin preguntar.
- Compilar sin avisos, pasar los tests y comprobarlo en la app de verdad. Decir claramente lo que no se ha podido probar.
- Código sencillo antes que ingenioso. Comentar el porqué de lo que no sea evidente, y lo propio de Avalonia comparándolo con Blazor.
- Las mínimas dependencias. Docker y EF se usan ejecutando `docker` y `dotnet`, sin bibliotecas.
- Todo asíncrono: la ventana no se congela nunca.
- Los errores (`TallerException`) dicen qué ha pasado y qué se puede hacer.

## Comandos

```bash
dotnet build Taller.slnx
dotnet test --solution Taller.slnx
dotnet run --project src/Taller.App
./instalar.sh
```

## Estructura

- `src/Taller.Core`: la lógica, sin nada de interfaz.
  - `Processes`: lanzar programas (`CommandRunner` para los cortos, `RunningProcess` para los largos) y pararlos con todos sus hijos.
  - `Projects`: leer soluciones, proyectos y perfiles; `ProjectRunner` arranca y vigila uno.
  - `Data`: cadenas de conexión, `SqlCmd` y `Redactor`, que tapa contraseñas.
  - `Sql`: contenedor, su log y la comprobación de que SQL Server responde.
  - `Backups`, `Migrations`, `Logs`, `Theming`.
- `src/Taller.App`: MVVM. `ViewModels` (estado y acciones), `Views` (XAML), `Theming` (colores y estilos). Las piezas se unen a mano en `App.axaml.cs`.
- `tests/Taller.Tests`: xUnit v3. `FakeRunner` sustituye a docker y dotnet; `LogsViewTests` abre la vista en memoria con Avalonia.Headless.

## Detalles que ya han dado problemas

- **Contraseña:** se pasa a `docker exec` con `-e SQLCMDPASSWORD` sin valor y puesta en el entorno del proceso. Nunca en los argumentos.
- **PATH:** desde el menú no se carga la terminal. `ToolPath` añade los shims de mise y `~/.dotnet/tools`.
- **Procesos:** cada uno se lanza con `setsid`; para pararlo se busca todo lo de su sesión. `dotnet watch` ignora SIGTERM y hay que forzarlo.
- **Parar SQL Server 2025:** el proceso 1 del contenedor es un script que no reenvía SIGTERM. Se envía además a su hijo.
- **Restaurar:** si falla a medias, la base queda en `RESTORING` y no admite `ALTER DATABASE`: `SINGLE_USER` y `MULTI_USER` solo se piden si está `ONLINE`.
- **`docker cp`** deja el archivo a nombre de otro usuario: se corrige con `docker exec -u 0`.
- **`dotnet ef`** no restaura paquetes ni explica los errores de compilación: antes se ejecuta `dotnet build`. Con la base bloqueada tarda minutos: antes se comprueba si responde.
- **`database update` sin migración de destino**, para que EF nunca deshaga nada.
- **Foco:** un botón que se desactiva lo pierde. Véase `FocusExtensions`.
- **`dotnet watch`** muestra `Failed to read …staticwebassets.development.json`: fallo del SDK (dotnet/sdk#54309), no es un error.
- **Wayland nativo:** falla con tildes y al pegar (AvaloniaUI/Avalonia#23268 y #22887). Por eso XWayland, en `Program.cs`.

## Probar copias y migraciones sin tocar `mssql`

Un contenedor temporal en otro puerto, con una contraseña inventada, y `XDG_CONFIG_HOME` apuntando a otra carpeta con un `taller/ajustes.json` que indique ese contenedor y una solución de ejemplo:

```bash
MSSQL_SA_PASSWORD=… docker run -d --rm --name taller-prueba -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD -p 127.0.0.1:14330:1433 mcr.microsoft.com/mssql/server:2025-latest
```

La carpeta de copias es siempre `~/Copias-SQL`: al terminar, borrar solo las de `TallerPruebas`.
