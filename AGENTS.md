# Guía para agentes

## Proyecto

Bingo Tico es una aplicación web de bingo de 75 bolas. Usa ASP.NET Core 10, Razor Pages, Entity Framework Core con SQLite, SignalR y TypeScript. Consulte `README.md` para instalación, funcionamiento y publicación.

## Organización

- `Program.cs`: configuración de servicios, seguridad HTTP, SQLite y rutas.
- `Controllers/GamesController.cs`: API de partidas, participantes y credenciales.
- `Services/BingoRules.cs`: generación de cartones y dichos; `BingoService.cs`: operaciones de partidas; `PlayerPresence.cs`: presencia en memoria.
- `Data/BingoDbContext.cs` y `Migrations/`: modelo y migraciones de SQLite.
- `Hubs/BingoHub.cs`: grupos de SignalR y registro de presencia.
- `Pages/`: páginas Razor; `Client/`: fuentes TypeScript; `wwwroot/`: recursos estáticos.
- `Tests/`: pruebas .NET y del cliente.

## Comandos

Desde la raíz, con el SDK .NET 10 y Node.js/npm:

```powershell
npm ci
npm run build
dotnet restore
dotnet run --launch-profile https
```

`npm run build` compila `Client/` en `wwwroot/js/` y copia la biblioteca de SignalR. Modifique TypeScript, no solo el JavaScript generado. Para validar cambios, use las pruebas relevantes; los conjuntos completos son:

```powershell
npm test
dotnet test Tests\Tests.csproj
```

## Invariantes y precauciones

- El servidor genera cartones y realiza el sorteo. El moderador revisa los cartones y determina el bingo manualmente; las marcas manuales son locales al navegador.
- La lectura de números utiliza voz sintetizada del navegador, activada por el usuario. El sonido de tómbola es independiente. No reinstale grabaciones de voz salvo que se solicite.
- Mantenga las rutas compatibles con una subaplicación IIS: el cliente construye URL relativas a la base de la aplicación.
- Los enlaces privados dan acceso a roles de anfitrión o participante. No incluya tokens, cookies, enlaces privados ni datos reales en código, registros, pruebas o documentación.
- Preserve la protección antifalsificación, la autorización por rol, las cookies, la protección de `App_Data` y el comportamiento HTTPS cuando modifique rutas o despliegue.
- La base `App_Data/bingo.db` se crea en la raíz de contenido, normalmente junto a los binarios, y se migra al iniciar. Preserve los datos existentes y añada migraciones cuando cambie el modelo; no borre bases ni artefactos del usuario.
- SignalR, la presencia y el límite de solicitudes son locales al proceso. No suponga que una instalación de varias instancias funciona sin coordinación adicional.
- No edite dependencias vendorizadas en `wwwroot/lib/` ni archivos de `node_modules/`, `bin/`, `obj/` o `publish*/` para implementar cambios. Conserve los archivos ignorados del usuario.
- Mantenga los mensajes de interfaz y la documentación en español, siguiendo las convenciones existentes.
