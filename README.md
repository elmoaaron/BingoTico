# Bingo Tico

Aplicación web de bingo de 75 bolas para organizar partidas con anfitrión y participantes.

Construida con **ASP.NET Core 10**, **Razor Pages**, **TypeScript**, **SignalR** y **SQLite**. Permite crear partidas, generar cartones, sacar bolas en tiempo real y anunciar cada número con la voz sintetizada disponible en el navegador.

## Funciones principales

- Sorteo de bolas del 1 al 75 por el servidor.
- Cartones de 5 × 5 con columnas B-I-N-G-O y centro libre.
- Actualización en tiempo real mediante SignalR.
- Vista pública y enlaces privados para anfitrión y participantes.
- Consulta de cartones conectados y marcado manual local.
- Historial de bolas, tablero completo y animación de tómbola.
- Voz sintetizada con selección de voces disponibles en el dispositivo.
- Temas claro, oscuro y navideño.
- Persistencia de partidas y cartones en SQLite.
- Sin cuentas ni credenciales externas.

## Requisitos

- SDK **.NET 10**
- **Node.js** y npm
- IIS con el **ASP.NET Core Hosting Bundle** para publicar en Windows

No se requiere un servidor de base de datos externo.

## Ejecutar en desarrollo

```powershell
npm ci
npm run build
dotnet restore
dotnet tool restore
dotnet dev-certs https --trust
dotnet run --launch-profile https
```

La primera ejecución crea `App_Data\bingo.db` y aplica las migraciones pendientes. Con `dotnet run`, la ubicación habitual es `bin\Debug\net10.0\App_Data`.

## Pruebas

```powershell
npm test
dotnet test Tests\Tests.csproj
```

Las pruebas cubren el flujo del cliente, la persistencia SQLite, la presencia de participantes y el despliegue HTTP.

## Publicación en IIS

1. Instale y reinicie el ASP.NET Core Hosting Bundle compatible con .NET 10.
2. Compile el contenido web:

   ```powershell
   npm ci
   npm run build
   dotnet publish BingoTico.csproj -c Release -o .\publish
   ```

3. Cree un sitio o aplicación IIS con el contenido publicado y un grupo de aplicaciones **Sin código administrado**.
4. Cree manualmente `App_Data` dentro de la raíz publicada.
5. Conceda a la identidad del application pool permisos de lectura y ejecución sobre el sitio, y permisos de modificación sobre `App_Data`:

   ```powershell
   icacls "C:\ruta\del\sitio\App_Data" /grant "IIS AppPool\BingoTico:(OI)(CI)M"
   ```

6. Configure HTTPS con un certificado válido y habilite WebSockets para optimizar SignalR.
7. Inicie el sitio y confirme que `/App_Data/bingo.db` no sea accesible desde el navegador.

Para publicar en una subruta como `/BingoTico`, conserve ese prefijo en el enlace base y asegúrese de que IIS haya configurado la aplicación con la ruta correspondiente.

## Base de datos y respaldos

SQLite guarda la información en `App_Data\bingo.db`. Antes de actualizar, detenga el application pool y respalde toda la carpeta `App_Data`, incluidos los archivos `bingo.db-wal`, `bingo.db-shm` y los diarios de recuperación.

Al restaurar, detenga el sitio y restaure todos los archivos del respaldo como un conjunto único. Use una carpeta local persistente y una sola instancia de la aplicación. Para varias instancias se requiere coordinación adicional de SignalR y del límite de solicitudes.

La aplicación excluye `App_Data` de las compilaciones y del control de versiones.

## Seguridad y operación

- Los enlaces privados contienen secretos en el fragmento de la URL y no se envían al servidor al cargar la página.
- Guarde por separado los enlaces del anfitrión y de los participantes.
- Las cookies son `HttpOnly`, `SameSite=Strict` y usan `Secure` bajo HTTPS.
- Un navegador conserva su cartón por partida mediante una cookie.
- Las funciones de voz sintetizada dependen de las voces instaladas en el navegador y del sistema operativo.
- El participante declara su nombre libremente; no hay identificación ni autenticación.
- La aplicación está diseñada para una instancia: no incluye backplane de SignalR ni almacenamiento distribuido.

En redes públicas se recomienda HTTPS y restricción de acceso en IIS o en el firewall.

## HTTP en una red de confianza

HTTP puede habilitarse explícitamente mediante `Bingo__AllowHttp=true` en el `web.config` publicado. Esta opción desactiva el redireccionamiento HTTPS y HSTS, por lo que solo debe usarse en una red controlada.

Las cookies no pueden marcarse como `Secure` bajo HTTP y los enlaces privados pueden ser observados por terceros. La reproducción de voz y las APIs del navegador pueden requerir interacción o un contexto seguro.
