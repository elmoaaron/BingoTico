# Instrucciones para GitHub Copilot

Consulte `AGENTS.md` en la raíz para conocer la arquitectura, los comandos y las precauciones del proyecto. Consulte también `README.md` para las instrucciones de desarrollo y publicación.

- Use las fuentes de `Client/` para cambios de cliente y ejecute `npm run build` para generar `wwwroot/js/`.
- Conserve las reglas del servidor, las protecciones de acceso y la compatibilidad con subrutas de IIS.
- Mantenga los mensajes y la documentación en español.
- Ejecute las pruebas relevantes de `Tests/`; los comandos generales son `npm test` y `dotnet test Tests\Tests.csproj`.
- No incluya datos reales, credenciales, bases SQLite ni publicaciones en el repositorio.
