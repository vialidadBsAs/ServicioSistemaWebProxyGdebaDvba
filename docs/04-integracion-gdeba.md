# Integracion GDEBA

## Autenticacion Tecnica

La autorizacion hacia GDEBA se realiza mediante JWT:

- Endpoint PROD: `https://iop.gba.gob.ar/servicios/JWT/1/REST/jwt`
- Autenticacion: `Authorization` con Basic Auth.
- Credenciales: `username` y `password`.

La infraestructura contiene `GdebaJwtTokenProvider`, que obtiene el token por ambiente configurado y lo entrega a los gateways SOAP. El provider acepta respuestas donde el token venga como texto plano o dentro de propiedades JSON habituales como `token`, `access_token`, `jwt` o `id_token`.

Las credenciales deben almacenarse mediante configuracion segura:

- Variables de entorno.
- User Secrets para desarrollo .NET.
- Secret manager institucional si estuviera disponible.
- Archivo de configuracion local excluido de control de version solo para desarrollo.

No se deben registrar en logs:

- Username/password.
- Token JWT completo.
- Header Authorization completo.

## SOAP

Los servicios autorizados son SOAP 1.0.

El consumo SOAP debe encapsularse en gateways/adapters de infraestructura. La capa Application no debe construir XML ni conocer detalles de WSDL.

Implementaciones actuales:

- `SoapGdebaExpedienteGateway`, para `consultarExpedienteDetallado` y `buscarHistorialPasesExpediente`.
- `SoapGdebaDocumentoGateway`, para `buscarDetallePorNumero`.

`buscarDetallePorNumero` requiere el usuario de consulta del ambiente. Se configura fuera del repositorio en `Gdeba:Environments:{ambiente}:Soap:Services:ConsultaDocumento:UsuarioConsulta`; el gateway arma el nodo `request` con `assignee`, `numeroDocumento`, `numeroEspecial` y `usuarioConsulta` segun el contrato SOAP.

Los gateways SOAP registran invocaciones para control de cuotas mediante `IRegistroInvocacionesGdeba`. Una invocacion cuenta como consumo si GDEBA proceso el pedido: hubo respuesta y no fue un rechazo de acceso del gateway IOP (HTTP 401/403, por ejemplo una IP no habilitada). Ademas se registra origen, ambiente, estado HTTP, duracion y resultado.

### GDEBA no accesible

`GdebaNoAccesibleException.EsNoAccesible` es la unica definicion del criterio: rechazo de acceso del gateway (401/403), ausencia de respuesta (falla de red o timeout de transporte) o imposibilidad de obtener el token de acceso. Esto ultimo lo informa `GdebaJwtTokenProvider` con `GdebaNoAccesibleException` cuando el servicio de tokens de IOP no entrega un token, cualquiera sea el estado que devuelva (el 13/11/2026 respondio 503 y luego 401 "Error al validar el certificado"): sin token el pedido nunca llega a GDEBA, y la respuesta cruda de IOP queda solo en el log. Todo error devuelto por GDEBA (500, 404, 200 con fallo, SOAP Fault) es una falla de ese pedido. La distincion se apoya en datos reales: los errores de expedientes antiguos llegan como HTTP 500 tras ~28-30 s y no deben confundirse con falta de acceso.

- Origen del corte: `GdebaNoAccesibleException.Origen` (`OrigenGdebaNoAccesible`) distingue `CredencialesIop` (el servicio de tokens de IOP no entrego el token, o no respondio) de `ServicioGdeba` (rechazo del gateway o falta de respuesta al pedido). El sensor de conexion lo conserva mientras esta caido y la Api lo informa en la cabecera `X-Gdeba-Motivo` (`credenciales-iop` / `servicio-gdeba`) y en `api/gdeba/estado`; el front lo agrega entre parentesis al cartel global de sin conexion. El efecto para el usuario es el mismo en ambos casos.
- Quien alimenta el sensor: `GdebaAuthenticationHandler`, paso obligado de toda llamada real, registra exito ante cualquier respuesta que no sea 401/403 y falla ante 401/403, falta de token o error de transporte; la cancelacion por timeout la registran los servicios y, como red final, `GdebaExceptionMiddleware` al responder el 503. Asi el cartel global no depende de que operacion se invoco (antes solo lo marcaban la consulta de expediente y la descarga del PDF, y una falla en el enriquecimiento previo a la descarga no lo encendia).
- La marca del sensor y la respuesta desde la copia local son solo para una persona que espera en pantalla (origen `Interactiva` o `RefrescoManual`). Los procesos (`WorkerProgramado`, `Administrativo`, `Mensajeria`) no las usan (`ExpedienteService.UsaRespaldoLocal`): si una llamada no llega a GDEBA, la falla sube con su motivo, esa corrida se corta y la siguiente intenta de nuevo sin memoria de la anterior. Hasta el 1/12/2026 el detallado heredaba el comportamiento de pantalla: una sola llamada sin respuesta en medio de una corrida encendia la marca, el expediente se daba por leido desde la copia local y todas las corridas siguientes cortaban con "GDEBA figura como no accesible" sin intentar nada.
- Diagnostico de un corte: la corrida del detallado que se interrumpe queda `Fallida` con un resumen que dice en que expediente fallo, el motivo de esa llamada y cuantos expedientes se habian leido antes (`DetallarExpedientesPendientesResult.Corte`); los contadores de la ejecucion se conservan. El log del Worker registra una linea con expediente y motivo, y el proveedor de tokens agrega el tipo y el detalle de la falla de transporte.
- Recuperacion del sensor (pantalla): cualquier llamada real que GDEBA responda lo restablece, y ademas la sonda en segundo plano. Hasta el 1/12/2026 esa sonda no llegaba a ejecutarse nunca por un desborde en el calculo de su freno.
- Api: ante "no accesible" se marca el sensor de conexion y se responde desde la copia local (`FallbackCache`) cuando existe; el expediente no se marca como rechazado por GDEBA.
- Worker: la corrida en curso se corta en la primera falla de acceso (una sola llamada, sin consumo de cuota) y queda `Fallida` con el motivo. No hay reintentos fuera de agenda: cada corrida programada respeta su horario y su ventana, y la proxima corrida programada vuelve a intentar en su turno (el descubrimiento, al dia siguiente). Asi un corte de acceso nunca desplaza una corrida hacia la ventana de otro worker, y el historial no suma filas respecto de un dia normal. Excepcion desde el 9/12/2026: el detalle de expedientes dejo de repetirse por intervalo y corre una sola vez por dia, asi que la segunda oportunidad que antes le daba la corrida siguiente ahora esta dentro de la misma corrida: ante una falla de acceso espera 5 minutos y sigue desde el expediente pendiente, hasta 3 veces (`ExpedienteDetalladoWorker.ReintentosPorGdebaNoAccesible`); si tampoco llega queda `Fallida` con el motivo y lo pendiente pasa al dia siguiente. No usa la marca del sensor ni guarda memoria entre corridas.
- Un rechazo de GDEBA en una consulta de descubrimiento se registra y la corrida sigue con la siguiente.

Requisito tecnico:

```http
Content-Type: application/xml; charset=UTF-8
```

Este requisito es especialmente importante para parametros con acentos o caracteres especiales.

## Manejo de Ambientes

La configuracion debe soportar:

- `HML`
- `PROD`

Cada ambiente debe definir:

- Endpoint JWT.
- WSDL o endpoint SOAP por servicio.
- Credenciales.
- Timeouts.
- Politicas de reintento.
- Flags de logging tecnico.

## Errores

Los errores externos deben normalizarse antes de llegar a aplicaciones consumidoras.

La API contiene `GdebaExceptionMiddleware`, que transforma `GdebaOperationException` en una respuesta `502 Bad Gateway` con `ProblemDetails`, operacion GDEBA, estado HTTP externo cuando existe y codigo SOAP cuando corresponde.

Categorias recomendadas:

- Error de autenticacion GDEBA.
- Token expirado o invalido.
- Servicio GDEBA no disponible.
- Timeout.
- Fault SOAP.
- Peticion invalida por formato.
- Recurso inexistente.
- Respuesta vacia no esperada.
- Respuesta parcial.

El proxy debe registrar el detalle tecnico internamente, pero devolver a consumidores una respuesta estable.

## Observabilidad

Cada llamada a GDEBA debe registrar:

- Aplicacion interna solicitante.
- Operacion interna solicitada.
- Metodo GDEBA invocado.
- Ambiente.
- Fecha y hora.
- Duracion.
- Resultado.
- Si uso cache o llamada externa.
- Identificador de correlacion.
- Numero de expediente/documento cuando aplique.

Datos sensibles deben enmascararse.

## Evolucion

Si GDEBA migra de SOAP a REST o habilita nuevos metodos:

- Se agregara o reemplazara la implementacion del gateway.
- Se mantendran contratos internos del proxy siempre que sea posible.
- No deberia requerirse modificar sistemas consumidores.

