# Surtia | Reposición de materiales

Aplicación MVC para revisar existencias, proponer compras y registrar la llegada de materiales. El asistente interpreta el material solicitado. La política de inventario calcula la cantidad y el supervisor decide si procede.

![Panel de abastecimiento con una propuesta pendiente](docs/panel.png)

## Demostración en tres minutos

1. Entra como Operador y escribe `Reponer PEL-045`. Con IA habilitada también puedes escribir `Necesito película protectora`.
2. Revisa el cálculo. El saldo es 46, se consumen 12 piezas por día, el plazo es de 5 días y la reserva de 20. El mínimo es 80. Para cubrir una semana adicional hacen falta 118 piezas. Al comprar en paquetes de 10, la propuesta es de 120.
3. Cierra sesión. Entra como Supervisor, documenta la decisión y aprueba. Si activaste el conector, pulsa **Enviar al ERP**.
4. Vuelve al perfil Operador y confirma la recepción. Verifica un saldo de 166 y abre el historial.

## Diseño

El controlador coordina identificación de SKU, consulta de catálogo, cálculo, explicación y revisión. Un código explícito tiene prioridad. Si el modelo devuelve un código ajeno al catálogo, se interrumpe la propuesta. La explicación generada es orientativa. El modelo carece de acceso a los métodos de aprobación, envío y recepción.

La revisión del material funciona como token de concurrencia de EF Core. Dos propuestas simultáneas sobre el mismo saldo compiten por la misma revisión. El cambio y su auditoría se guardan juntos. Una solicitud pendiente bloquea ajustes de ese artículo hasta resolver la revisión. La recepción es total y única.

- `GET /api/inventory` devuelve saldos, parámetros, mínimos y sugerencias con sesión iniciada.
- El conector recibe `{"type":"purchase.requested","reference":"<uuid>","sku":"PEL-045","units":120}`.
- Sin conector se puede recibir una compra aprobada localmente. Con conector se exige confirmación del ERP.
- Para la IA se transmite el texto y catálogo al identificar un material, y datos de existencias y consumo al explicar el cálculo.

Las pruebas verifican el redondeo, la aprobación por rol, el bloqueo de duplicados, la prevención de saldo negativo, la recepción única y el reintento del conector.

## Inicio local

Requiere el SDK de .NET 10. En Windows abre **Iniciar.cmd** desde la carpeta extraída. También puedes ejecutar desde PowerShell lo siguiente.

```powershell
$env:DOTNET_ENVIRONMENT = "Development"
dotnet run --no-launch-profile --urls http://127.0.0.1:5211
```

Abre [el panel local](http://127.0.0.1:5211). En Linux o macOS usa `DOTNET_ENVIRONMENT=Development dotnet run --no-launch-profile --urls http://127.0.0.1:5211`. El primer inicio descarga dependencias y crea SQLite con datos de demostración. No expongas este modo a la red.

| Perfil local | Contraseña local |
|---|---|
| Operador | demo-Operador |
| Supervisor | demo-Supervisor |

## Configuración opcional

| Variable de entorno | Función |
|---|---|
| ConnectionStrings__Main | Cadena de SQL Server para una base exclusiva, inicialmente vacía. Sustituye SQLite. |
| AI__Key | Clave de API para habilitar el proveedor de IA. Se factura por separado. |
| AI__Model | Identificador del modelo compatible con Chat Completions. Valor inicial gpt-4.1-mini. |
| Bridge__Url | Endpoint POST HTTPS de tu adaptador. HTTP solo en loopback para pruebas. |
| Bridge__Token | Token Bearer de ese adaptador. |
| Access__Operador y Access__Supervisor | Contraseñas distintas, de 14 caracteres o más fuera de desarrollo. |

Mantén los secretos fuera del repositorio. Activa servicios externos únicamente con datos autorizados. El receptor debe deduplicar por la cabecera `Idempotency-Key` y devolver 2xx al aceptar. Si falla la conexión, revisa el sistema receptor y reintenta desde el panel. Se conserva el identificador del evento. El conector define un contrato HTTP que requiere un adaptador para el proveedor elegido.

## Verificación reproducible

Compilación Release y pruebas de navegador ejecutadas en Linux con SQLite. Se probaron el modo local y servicios HTTP simulados, incluido un primer envío 503 seguido por 202 con la misma clave. La prueba genera una captura del panel y verifica el ancho móvil. Para repetirla usa Linux, Python 3.12 y el puerto 5291 libre.

```bash
dotnet publish -c Release -o ../demo
python -m pip install playwright
python -m playwright install --with-deps chromium
python tests/scenario.py ../demo
```

La carpeta .github/workflows contiene la misma verificación para GitHub Actions. La ejecución remota depende de publicar el repositorio y habilitar Actions.

## Despliegue de evaluación en IIS

1. Prepara Windows Server con IIS y el Hosting Bundle de .NET 10. Crea una base exclusiva en SQL Server y configura la conexión cifrada con certificado confiable.
2. Ejecuta `dotnet publish -c Release -o ../sitio-Surtia`. Comprueba que se generó web.config. Copia el contenido al directorio del sitio.
3. Asigna un grupo de aplicaciones exclusivo en modo **No Managed Code**, permisos mínimos de lectura y un enlace HTTPS. Configura Production, la conexión y ambas contraseñas en el entorno del proceso. Habilita la persistencia protegida de claves de Data Protection.
4. Inicia una sola instancia. El inicio usa EnsureCreated y carga ejemplos si la tabla principal está vacía. Requiere permisos iniciales para crear tablas. Comprueba `GET /health`, el inicio de sesión y el flujo completo en una base de ensayo.

Pendiente de validar en IIS, SQL Server y proveedores reales. Para uso corporativo sustituye las cuentas compartidas por identidad individual, usa migraciones versionadas, retira la carga de ejemplos y define retención, respaldos y monitoreo. El historial actual identifica el perfil, no a una persona.
