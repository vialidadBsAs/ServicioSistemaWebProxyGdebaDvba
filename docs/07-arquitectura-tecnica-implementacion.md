# Guia Tecnica de Arquitectura e Implementacion

Version: 0.3  
Fecha: 31/05/2026  
Estado: Borrador tecnico actualizado al feature de modelo persistente

## 1. Proposito de Esta Guia

Este documento explica como debe entenderse y evolucionarse la solucion **Servicio Sistema Web Proxy GDEBA-DVBA** desde el punto de vista tecnico.

No es un inventario de archivos. La intencion es que sirva como guia para un desarrollador que abre la solucion en Visual Studio 2022 y necesita responder preguntas concretas:

- Que responsabilidad tiene cada capa.
- Como entra una request HTTP y que recorrido hace.
- Donde se implementa un nuevo metodo GDEBA.
- Como se cambia de una implementacion fake a una implementacion SOAP real.
- Como se maneja la configuracion de ambientes HML y PROD.
- Que decisiones tecnicas no deben romperse.
- Que errores de diseño deben evitarse.

La solucion todavia esta en una etapa inicial. Por eso este documento describe tanto lo que ya esta implementado como el criterio tecnico que deberia guiar los siguientes pasos.

## 2. Idea Central de la Arquitectura

El proxy no debe ser una simple coleccion de controladores que llaman servicios SOAP. Tampoco debe convertirse en el backend funcional de los sistemas internos de Obras, Licitaciones o Certificaciones, etc.

La idea central es construir una capa institucional de integracion con GDEBA. Esa capa debe resolver, de forma centralizada, los problemas tecnicos comunes:

- Autenticacion tecnica contra GDEBA.
- Seleccion de ambiente HML o PROD.
- Consumo de servicios SOAP autorizados.
- Posible evolucion futura a REST.
- Cache local.
- Auditoria.
- Identificacion de la aplicacion consumidora.
- Normalizacion de respuestas y errores.

Para lograrlo, la solucion se organiza con un enfoque de arquitectura limpia. Esto significa que las reglas y casos de uso del proxy no deben depender directamente de ASP.NET Core, Entity Framework, SQL Server, SOAP, JWT ni archivos `appsettings.json`.

La direccion deseada es:

```text
API / Worker
    usan Application
        usa Domain
        define interfaces
    usan Infrastructure
        implementa interfaces de Application
```

La capa `Application` expresa lo que el proxy necesita hacer. La capa `Infrastructure` resuelve como se hace tecnicamente.

## 3. Lectura Rapida de los Proyectos

La solucion esta separada en proyectos con responsabilidades distintas.

```text
ServicioSistemaWebProxyGdebaDvba.sln
  src/
    ServicioSistemaWebProxyGdebaDvba.Api
    ServicioSistemaWebProxyGdebaDvba.Application
    ServicioSistemaWebProxyGdebaDvba.Domain
    ServicioSistemaWebProxyGdebaDvba.Infrastructure
    ServicioSistemaWebProxyGdebaDvba.Worker
```

### 3.1 Domain

`Domain` contiene conceptos propios del proxy. No debe conocer detalles de HTTP, SOAP, controladores, archivos `appsettings.json` ni clientes externos.

El dominio debe responder a la pregunta: **que conceptos existen en el proxy y que reglas propias tienen?** Pero esos conceptos no son todos del mismo tipo. Es importante distinguir datos GDEBA, control de cache, auditoria, value objects, enumeraciones y clases base.

#### Entidades de Datos GDEBA

Las entidades de datos GDEBA representan la informacion funcional que el proxy decide reproducir localmente para poder responder con independencia parcial de GDEBA.

Ejemplos actuales:

- `Expediente`
- `MovimientoExpediente`
- `DocumentoGdeba`
- `DocumentoArchivoLocal`
- `ExpedienteDocumento`
- `TipoDocumentoGdeba`
- `TrataGdeba`
- `EjecucionWorker`
- `TrataHabilitadaVialidad`
- `TemaExpediente`

`Expediente` representa la definicion local de un expediente GDEBA con sus datos propios. No es reemplazado por un value object: el value object solo modela el numero compuesto.

`MovimientoExpediente` representa el historial/pase del expediente. No existe una entidad separada llamada historial para guardar los mismos datos, porque el historial esta compuesto por movimientos.

`TrataGdeba` representa el catalogo amplio de tratas informado por GDEBA, pero no es la referencia principal para el cache local de expedientes viales.

`TrataHabilitadaVialidad` representa la trata operativa del sistema local. Incluye organismo, reparticion, permisos de caratulacion o reserva y los campos devueltos por `buscarTratasPorCodigo`: acronimo GEDO, estado, identificador interno `idTrata`, caracteristicas automaticas/manuales y tipo de reserva. Los expedientes cacheados se relacionan con esta entidad.

`TemaExpediente` representa una clasificacion institucional compartida, por ejemplo Obras o Finanzas. `TemaExpedienteTratas` conserva la asignacion y referencia mediante claves foraneas tanto al tema como a la fila concreta de `TratasHabilitadasVialidad`. Ambas entidades son padres de las asignaciones guardadas en la tabla intermedia. Esta clasificacion de dominio no forma parte de la configuracion del Worker.

`DocumentoArchivoLocal` representa la ubicacion y metadatos del archivo guardado local o externamente. La base no guarda el binario del PDF/Word; guarda referencias, tipo de archivo, hash, longitud y fechas de descarga/verificacion.

#### Entidades de Control de Cache

Las entidades de control de cache representan frescura, fechas de consulta, vencimiento y fuente de respuesta. Estan separadas fisicamente de las entidades de datos para no mezclar informacion funcional GDEBA con metadatos operativos del proxy.

Ejemplos actuales:

- `ExpedienteCacheControl`
- `HistorialExpedienteCacheControl`
- `DocumentoCacheControl`
- `TrataCacheControl`

`ExpedienteCacheControl` controla la frescura de los datos principales del expediente.

`HistorialExpedienteCacheControl` controla la frescura del historial/movimientos. Se mantiene separado porque el expediente y sus movimientos pueden tener politicas de refresco diferentes.

`DocumentoCacheControl` controla la frescura de la metadata del documento. El archivo local se modela aparte mediante `DocumentoArchivoLocal`, porque una cosa es saber si la metadata esta fresca y otra es saber donde esta almacenado el archivo descargado.

#### Auditoria y Aplicaciones Consumidoras

`AplicacionConsumidora` representa una aplicacion interna que puede consumir el proxy. Puede evolucionar hacia estado activo/inactivo, permisos, nombre visible, responsable tecnico o politicas de consumo.

`RegistroAuditoria` representa una ocurrencia concreta en el tiempo. Debe relacionarse con `AplicacionConsumidora` mediante clave foranea, no almacenar solo un texto suelto que despues no pueda relacionarse.

#### Value Objects

Los value objects representan valores del dominio que se comparan por su contenido, no por identidad. Suelen concentrar validacion, normalizacion o reglas pequeñas asociadas a un dato.

Ejemplo actual:

- `NumeroGdebaCompleto`

`NumeroGdebaCompleto` representa el formato comun usado por GDEBA para expedientes, documentos y otros tipos documentales. No debe llamarse simplemente `Numero`, porque el numero numerico es solo una parte del identificador completo.

Partes persistidas del identificador:

- `GdebaNumeroCompleto`
- `GdebaTipo`
- `GdebaAnio`
- `GdebaNumero`
- `GdebaSistema`
- `GdebaReparticion`

#### DocumentoGdeba y Enriquecimiento Documental

`DocumentoGdeba` distingue entre el numero de actuacion que aparece en el expediente y el numero especial que aparece al consultar el detalle del documento. El codigo de la actuacion se conserva en `ActuacionTipoCodigo` (`RS`, `PV`, entre otros); el acronimo documental devuelto por el detalle se conserva en `TipoDocumentoCodigo` (`RESO`, `RESFC`, entre otros). No representan el mismo dato.

El numero de actuacion es el identificador detectado en listados de documentos del expediente, por ejemplo `RS-2023-33144875-GDEBA-DVMIYSPGP`. Con ese dato ya se puede registrar la existencia del documento y relacionarlo con el expediente, aunque todavia no se conozca su metadata completa.

El numero especial es el identificador propio del modulo documental, por ejemplo `RESO-2023-1743-GDEBA-DVMIYSPGP`. Este dato no viene en `buscarExpediente` ni en `consultarExpedienteDetallado`; se obtiene al consultar el detalle documental. Por eso `DocumentoGdeba` permite nacer con metadata incompleta y enriquecerse posteriormente.

El enriquecimiento se implementa sobre `buscarDetallePorNumero` del gateway documental. La operacion unitaria permite enriquecer manualmente un documento especifico, y el proceso por lote reutiliza esa misma operacion para documentos pendientes. Esto evita duplicar reglas cuando una consulta interactiva futura necesite completar metadata al mostrar historicos de documentos oficiales o vinculados. El Worker limita su lote mediante la tabla `Configuracion_TemasEnriquecimientoMetadataDocumento`: un documento es elegible cuando esta vinculado a un expediente cuya trata pertenece a un tema habilitado. La prioridad de esa configuracion define el orden en que los temas completan el lote y la ausencia de temas habilitados detiene el proceso sin consumir cuota.

El tipo documental se separa en codigo, codigo GDEBA, nombre, descripcion, familia, estado y tipo de produccion. Esto evita asumir que toda resolucion se identifica solo con `RESO`, ya que el catalogo GDEBA puede contener varios acronimos relacionados con resoluciones, como `RESO`, `RESCO`, `RESFC` u otros. Para soportar reglas futuras se agrega `TipoDocumentoGdeba`, con banderas como `EsResolucion`.

Una respuesta real de `consultarTipoDocumento` para `RESO` mostro que `acronimo` y `codigoTipoDocumentoGDEBA` no significan lo mismo: `acronimo=RESO` y `codigoTipoDocumentoGDEBA=RS`. Tambien confirmo atributos booleanos como `esAutomatica`, `esComunicable`, `esConfidencial`, `esEmbebido`, `esEspecial`, `esFirmaConjunta`, `esFirmaExterna`, `esManual`, `esNotificable`, `tieneTemplate` y `tieneToken`.

`ReparticionGdeba` y `SectorGdeba` son catalogos locales de solo codigo y descripcion, sin fechas de deteccion ni otro seguimiento (tablas `ReparticionesGdeba` y `SectoresGdeba`; el sector se identifica por reparticion + codigo porque el mismo codigo de sector existe en distintas reparticiones). No se cargan a mano ni desde un catalogo externo: cada historial de pases de GDEBA informa codigo y descripcion de la reparticion y del sector de origen y de destino de cada pase, y `ICatalogoReparticionesGdebaService` los vuelca al catalogo dentro de la misma unidad de trabajo con la que `ExpedienteService` aplica el historial. Los movimientos persistidos siguen guardando solo el codigo; la descripcion se resuelve por el catalogo. La cabecera del expediente (`CabeceraExpedienteDto`) sale completada con la reparticion caratuladora (la del numero GDEBA) y las descripciones de reparticion caratuladora, reparticion actual y sector destino, resueltas por `ICatalogoReparticionesGdebaService.CompletarDescripcionesAsync`; si el catalogo todavia no conoce un codigo, la descripcion viaja nula y la pantalla muestra solo el codigo. Hasta octubre de 2026 esas descripciones se descartaban en el gateway y solo existia el nombre de la reparticion de Vialidad en el catalogo de tratas.

`TipoDocumentoGdeba` se mantiene como catalogo local por acronimo. Al enriquecer un documento, el proxy primero busca el tipo local; si no existe y queda cuota disponible, invoca `consultarTipoDocumento`, incorpora el catalogo completo y asigna `DocumentoGdeba.TipoDocumentoId`. `DocumentoGdeba` no repite nombre ni descripcion del tipo: conserva el codigo detectado y el vinculo opcional, para permitir que el resto de su metadata se guarde aunque GDEBA no devuelva el catalogo del tipo.

El catalogo no depende solo de la observacion: la migracion `CargaCatalogoTiposDocumentoGedo` siembra los tipos documentales del arbol "Iniciar Produccion de Documento" de GEDO (`docs/gedo-tipos-documento.tsv`, 1.704 tipos con familia, nombre, descripcion y caracteristicas), porque IOP solo habilita la operacion unitaria `consultarTipoDocumento` y las alertas documentales necesitan elegir tipos especificos que todavia no circularon. La parte SQL de la migracion (`*.Datos.cs`) se genera con `docs/gedo-tipos-documento.migracion.js`; el `MERGE` inserta lo que falta y en los tipos ya conocidos solo rellena columnas en NULL, sin pisar lo que informo GDEBA. Los tipos sembrados nacen sin sigla (`CodigoTipoDocumentoGdeba`); la familia es el mismo texto que devuelve GDEBA (incluido el literal "Sin Familia") y las caracteristicas se mapean a `TipoProduccion` (con el vocabulario de GDEBA: `IMPORTADO`, `LIBRE`, `TEMPLATE`, `IMPORTADO-TEMPLATE`), `TieneTemplate`, `EsFirmaConjunta`, `EsFirmaExterna`, `TieneToken`, `EsEspecial`, `EsNotificable` y `EsConfidencial`. Por eso el enriquecimiento consulta `consultarTipoDocumento` tambien cuando el tipo existe pero no tiene sigla, y completa la fila con la respuesta. La traduccion de la respuesta de GDEBA a la fila del catalogo (crear o completar, sin guardar) esta en `ICatalogoTiposDocumentoGdebaService`, compartida por el enriquecimiento y las alertas.

El selector de alertas documentales lista las siglas observadas en los documentos y, debajo de cada una, sus tipos especificos: los observados con su cantidad y los del catalogo con sigla confirmada por GDEBA con 0. Un tipo del catalogo sin sigla no se ofrece: la sigla se completa con la operacion administrativa `POST api/gdeba/tipos-documento/completar` (`ICompletadoCatalogoTiposDocumentoService`), que recorre por tandas las filas sin sigla, invoca `consultarTipoDocumento` con origen `Administrativo` y sin control de cuota, desactiva las que GDEBA no reconoce, deja pendientes las que fallan y se corta si GDEBA no esta accesible. Al guardar una alerta, `AlertaDocumentalService` verifica contra el catalogo local que el tipo especifico pertenezca a la sigla elegida y rechaza con 409 si no coincide o no tiene sigla, porque el detector compara ambas; no consulta a GDEBA.

El tipo (`EX`, `IF`, etc.) diferencia si el identificador corresponde a expediente, informe/documento u otro elemento. Por eso no corresponde tener value objects separados solo por llamarse expediente o documento si el formato base es el mismo.

#### Enumeraciones

Las enumeraciones representan conjuntos cerrados de valores permitidos. Sirven para evitar strings libres en reglas internas.

Ejemplos actuales:

- `AmbienteGdeba`
- `FuenteRespuesta`

`AmbienteGdeba` permite expresar si una operacion se ejecuto contra HML o PROD. `FuenteRespuesta` indica si una respuesta provino de cache, de GDEBA o de una cache usada como fallback. No son entidades ni value objects complejos; son categorias controladas.

#### Clases Base

`DomainEntity` es una clase base tecnica de dominio para compartir identidad y compatibilidad con URF Trackable. Hereda de `URF.Core.EF.Trackable.Entity` para que los repositorios trackeables de URF puedan funcionar correctamente.

Se evita llamarla simplemente `Entity` para no confundirla con la clase `Entity` provista por URF ni con un concepto funcional del negocio.

La intencion de `Domain` es expresar conceptos propios del proxy, pero diferenciando claramente la naturaleza de cada elemento. No debe presentarse una entidad, un value object y un enum como si fueran objetos equivalentes.

### 3.2 Application

`Application` contiene los casos de uso del proxy. Es la capa que coordina una operacion concreta.

Ejemplo actual:

```text
ExpedienteService
```

Esta clase no deberia saber si GDEBA se consume por SOAP, REST, mock o una respuesta grabada. Solo sabe que necesita un `IGdebaExpedienteGateway`.

Eso es importante: `Application` define interfaces que representan necesidades del caso de uso. Luego `Infrastructure` provee la implementacion concreta.

### 3.3 Infrastructure

`Infrastructure` contiene los detalles tecnicos:

- Implementacion fake de GDEBA.
- Implementaciones SOAP para consulta de expediente y consulta documental.
- Configuracion de GDEBA.
- Acceso a SQL Server mediante EF Core.
- Registros URF `Repository`, `TrackableRepository` y `UnitOfWork`.
- Cliente JWT para autenticacion tecnica contra GDEBA.

Esta capa responde a la pregunta: **como se implementan tecnicamente las necesidades definidas por Application?**

Por ejemplo, Application pide un `IGdebaExpedienteGateway`. Infrastructure decide si ese gateway es fake, SOAP o REST, segun configuracion.

### 3.4 Api

`Api` es el borde HTTP del sistema. Expone endpoints internos para aplicaciones institucionales.

La API debe encargarse de:

- Recibir requests HTTP.
- Validar entrada basica.
- Invocar servicios de Application.
- Devolver respuestas HTTP.
- Ejecutar middleware transversal.

La API no debe construir XML SOAP, no debe leer credenciales GDEBA y no debe implementar reglas de cache directamente.

Las consultas de la pantalla de temas y tratas (`api/gdeba/consultas/expedientes` y sus rutas `caratula`, `caratula/valores-filtro`, `cobertura-detalle`, `documentos` y `documentos/cobertura-referencia`) reciben el filtro en el cuerpo por `POST` con JSON. Son lecturas; el metodo es solo el transporte: la seleccion de tratas es una lista que puede abarcar el catalogo entero (280 ids, unos 13 KB) y no entra en una query string, que Kestrel corta en 8 KB de linea de pedido e IIS en 2 KB. Hasta octubre de 2026 viajaban por `GET` con la lista repetida en la query y el tema "Todas" fallaba sin mensaje.

### 3.5 Worker

`Worker` es el componente preparado para tareas en segundo plano.

En este tipo de proyecto es importante porque la cache y la sincronizacion no siempre dependen de una request de usuario. Algunas tareas probablemente deban ejecutarse por agenda:

- Refrescar expedientes relevantes.
- Sincronizar datos por trata.
- Actualizar historiales.
- Reintentar procesos fallidos.
- Limpiar registros tecnicos.

El Worker debe reutilizar Application e Infrastructure. No debe tener una arquitectura paralela.

El Worker es un host separado de la API. Por eso tiene su propio contenedor de dependencias, su propio ciclo de vida y su propio `appsettings.json`. Cuando registra `AddApplication`, `AddInfrastructure` y `AddGdebaIntegration`, esas capas leen el `IConfiguration` del proceso Worker, no el de la API.

Actualmente el Worker ejecuta dos responsabilidades de fondo:

- Mantener vivos los consumers de MassTransit para trabajos asincronicos de cache.
- Ejecutar enriquecimiento documental programado para documentos con metadata incompleta.
- Descubrir expedientes programados a partir de temas institucionales y tratas configuradas.

Para enriquecimiento documental, el Worker conserva las decisiones operativas: si el proceso esta habilitado, si la hora local cae dentro de la ventana no pico, que operacion GDEBA se controla para cuota y cuantos documentos se autorizan en el lote. La consulta del consumo se realiza mediante `IConsultaCuotasGdeba`, pero la decision de ejecutar o no ejecutar el lote queda en el Worker.

El limite diario autorizado se obtiene exclusivamente de la configuracion persistida de cada operacion GDEBA. Los Workers no mantienen un segundo limite en `appsettings`; solamente pueden reservar parte del cupo mediante `CupoReservaDiaria`. Si una operacion no existe en el control de cuotas o no tiene limite diario, el proceso se omite sin invocar GDEBA.

La planificacion operativa de cada Worker se guarda en `Worker_ConfiguracionesProgramadas`: hay una fila por proceso tecnico y una estructura comun de datos. Incluye habilitacion, ventana horaria, reserva diaria y los parametros particulares que correspondan; los no aplicables permanecen nulos. Los nombres tecnicos de los procesos siguen definidos por `ProcesoWorker`, porque determinan la implementacion que se ejecuta. La API administrativa permite consultar y actualizar la configuracion y cada Worker la relee al comenzar su ciclo de un minuto, sin reiniciar el host.

La planificacion tambien es resistente a reinicios del host Worker. Antes de decidir una corrida programada, cada Worker consulta la ultima ejecucion con origen `WorkerProgramado` en `Worker_Ejecuciones` mediante `IWorkerExecutionService`. El descubrimiento de expedientes y el detalle de expedientes no repiten la corrida diaria si ya existe una ejecucion programada con fecha local del dia, y el enriquecimiento documental calcula su proxima ejecucion a partir de la ultima corrida persistida mas el intervalo configurado, en lugar de reiniciar el intervalo en cada arranque.

Al arrancar, cada Worker cierra ademas las ejecuciones de su proceso que quedaron en `EnEjecucion` por un corte abrupto del host: las marca como `Fallida` con un resumen que indica la interrupcion, junto con la solicitud manual asociada si existiera. Es un cierre administrativo del registro para que el monitoreo quede consistente; no reintenta el trabajo pendiente. Las unidades trata-estado confirmadas antes del corte permanecen persistidas y una ejecucion cerrada de este modo sigue contando como el intento programado del dia.

Las ordenes manuales siguen el ciclo de vida definido en `10-diseno-pantallas-workers.md`. Una solicitud puede crearse con un horario de inicio (`FechaInicioProgramada`, estado `Programada`): al tomar solicitudes, el Worker encola primero las programadas cuyo horario ya llego, en la misma unidad de trabajo. Una solicitud que el Worker todavia no tomo puede cancelarse (`Cancelada`, con usuario y fecha de cancelacion). La corrida programada diaria de descubrimiento puede omitirse por fecha mediante `Worker_OmisionesCorridaProgramada`; si existe la omision del dia, el Worker registra una ejecucion `Omitida` que menciona al operador y no consume cuota. Los procesos por intervalo no admiten omision: se pausan deshabilitando su configuracion programada.

El worker `ExpedienteDetallado` cierra el eslabon faltante del pipeline:
mantiene al dia el detalle (cabecera, documentos e historial de pases) de los
expedientes descubiertos. Cada corrida selecciona en tres fases, por prioridad
de trata (la misma configuracion del descubrimiento):

1. Seguidos por alguna persona cuyo detalle es anterior al dia de hoy.
2. Refresco por evidencia: ya detallados cuya `FechaModificacionGdeba`, la que
   informa la busqueda del descubrimiento, es posterior a la ultima consulta de
   su historial; la modificacion mas reciente primero. Es la unica senal de que
   hay cambios que la copia local no tiene: validada en octubre de 2026 contra
   14 mil expedientes, la fecha refleja todo pase o documento vinculado (puede
   moverse sin novedad visible, por ejemplo una reasignacion de tarea, pero
   nunca al reves).
3. Nunca detallados, del caratulado mas nuevo al mas viejo. Desde el 4/12/2026
   no hay drenaje del historico: son los que el descubrimiento trae como nuevos.

Desde el 9/12/2026 corre una sola vez por dia dentro de su ventana, despues del
descubrimiento, y no se repite por intervalo (`ConfiguracionProgramadaWorker.EsCorridaDiaria`).
El lote es el maximo de expedientes de esa corrida: con el volumen medido (50 a
250 modificados por dia habil) lo pendiente entra entero; si alguna vez lo
supera, el resto queda para la corrida del dia siguiente y el resumen informa
cuantos quedan. Como ya no hay una corrida posterior en la misma noche, ante
una falla de acceso a GDEBA la propia corrida espera 5 minutos y sigue desde el
expediente pendiente, hasta 3 veces, antes de cortarse. El vencimiento por calendario del cache queda como
respaldo para lo que el descubrimiento no alcanza (otras reparticiones,
aperturas manuales por numero); la apertura interactiva no cambia. No tiene
alcance de datos configurable y las invocaciones quedan registradas por el
modulo transversal. No agrega logica de consulta: `ExpedienteDetalladoWorkerService`
selecciona los candidatos y delega cada uno en `IExpedienteService.ObtenerCompletoAsync`
con origen `WorkerProgramado` (el origen viaja opcionalmente en los requests del
caso de uso y cae en `Interactiva`/`RefrescoManual` cuando no se indica). El
detalle de diseno esta en `10-diseno-pantallas-workers.md`.

La pantalla de ejecuciones se alimenta con `GET /api/gdeba/workers/{proceso}/panel`, resuelto por `IPanelEjecucionesWorkerReadStore` (read model de solo lectura, en `Workers/ReadStores`): devuelve la configuracion programada, la proyeccion de la corrida automatica (`Proyectada`, `EjecutadaHoy`, `OmitidaHoy` o `Pausada`, con la proxima corrida calculada de politica mas historial), las ordenes manuales vivas y las ejecuciones del dia. El historico no pertenece a ningun proceso: se consulta aparte con `GET /api/gdeba/workers/historico`, que devuelve las ultimas ejecuciones de todos los procesos en una sola lista ordenada por inicio (200 por defecto), de modo que el corte por cantidad cae en un unico momento y no deja huecos entre procesos de distinta frecuencia. La corrida automatica no se materializa como registro; la proyeccion se calcula en Application para que pantalla y Workers compartan la misma regla. El panel por proceso reemplazo al monitoreo global `GET /api/gdeba/workers`, que fue retirado junto con su consulta en Application al quedar sin consumidores.

El descubrimiento programado se ejecuta en dos pasos de `IDescubrimientoExpedientesWorkerService`: `PrepararAsync` arma el plan (las consultas trata-estado seleccionadas, ordenadas y recortadas, y sella el lote de la ejecucion) y `ConsultarAsync` procesa una consulta: invoca GDEBA, incorpora lo recibido, registra el resultado en la ejecucion y confirma todo en un unico `SaveChangesAsync`. El host recorre el plan abriendo **un scope por consulta**, es decir un `DbContext` por consulta. Con un unico scope para toda la corrida el contexto acumulaba todo lo incorporado (EF Core no desacopla las entidades al guardar) y cada guardado recorria un tracker cada vez mayor: en la corrida total de octubre de 2026 una consulta paso de 1 segundo al inicio a 10 segundos con 30 mil expedientes trackeados, aun con respuestas vacias. El scope por consulta mantiene cada guardado en el costo de su propia consulta. La cancelacion se lee de la base antes de invocar GDEBA, antes de guardar y otra vez despues de guardar: si entro durante el guardado y este la piso, se restituye y la corrida se detiene igual. Una consulta que GDEBA no puede responder (fault, respuesta que supera su limite de 500 elementos hijo, rechazo del gateway) se registra igual en `WorkerDescubrimiento_ExpedientesSegunTratasEstados` como consulta sin resultados: no vuelve a quedar primera por "nunca consultada", el interruptor del dia la saltea y, si falla de forma consecutiva, entra en pausa como una combinacion vacia. Un rechazo de acceso aislado (401/403 o sin respuesta) se cuenta como consulta fallida y la corrida sigue; el host la corta como "GDEBA no accesible" recien con tres rechazos de acceso seguidos. La definicion de "no accesible" no cambia (`GdebaNoAccesibleException.EsNoAccesible`); cambia cuando la corrida la da por cierta, porque en la corrida total de octubre de 2026 el gateway devolvio 403 para una unica combinacion cuya respuesta supera los limites de GDEBA y con el corte inmediato esa combinacion bloqueaba toda corrida posterior.

La logica reutilizable de enriquecer el detalle de un documento no vive en el Worker. Esta en Application mediante `IDocumentoDetailEnrichmentService`, que expone una operacion unitaria por documento y una operacion por lote de pendientes. Ambas terminan aplicando reglas del aggregate `DocumentoGdeba`.

El descubrimiento programado obtiene los temas habilitados desde `Configuracion_TemasDescubrimientoExpediente`, carga sus asignaciones de `TemaExpedienteTratas` junto con la correspondiente `TrataHabilitadaVialidad`, deduplica los codigos de trata y combina el resultado con `Configuracion_TratasDescubrimientoExpediente`. Una configuracion individual deshabilitada excluye la trata del tema; una habilitada permite priorizarla o incorporar una trata fuera de los temas. Las combinaciones trata-estado se ordenan primero por prioridad (tema, trata y estado) y recien despues por antiguedad de la ultima consulta, con las nunca consultadas como las mas antiguas: las prioritarias se consultan todos los dias y el resto rota de la mas vieja a la mas nueva dentro del presupuesto. Hasta la corrida total de octubre de 2026 la antiguedad iba primero, criterio de carga inicial que, una vez consultado todo el catalogo, ponia cualquier combinacion nueva o rezagada por delante de las prioritarias. El Worker no repite una combinacion ya consultada durante la fecha local actual, aunque conserve presupuesto. Esta restriccion no se aplica a las operaciones manuales de descubrimiento por trata o por estado.

### 3.6 Mensajeria con MassTransit y RabbitMQ

Para desacoplar la respuesta inmediata de la API del procesamiento pesado de cache, se incorpora mensajeria mediante MassTransit sobre RabbitMQ.

La API no debe ejecutar trabajo pesado con `Task.Run` ni procesar colecciones grandes antes de responder cuando el endpoint solo necesita devolver cabecera. En su lugar, publica un mensaje durable. El Worker consume ese mensaje y ejecuta la consolidacion de cache.

El flujo definido para el detalle de expediente es:

```text
ExpedienteService
    consulta GDEBA
    arma respuesta liviana
    solicita cache asincronica mediante IExpedienteCacheAsyncPublisher
    responde al cliente

MassTransitExpedienteCacheAsyncPublisher
    publica CachearDetalleExpedienteV1

RabbitMQ
    recibe y entrega el mensaje

CachearDetalleExpedienteConsumer
    consume CachearDetalleExpedienteV1

IExpedienteCacheAsyncProcessor
    ejecuta CachearDetalleAsync

ExpedienteService
    ejecuta ConsolidarDetalleEnCacheAsync
    consolida cabecera, documentos, relaciones y adjuntos
    actualiza estado de cache
```

La abstraccion de Application para solicitar trabajos asincronicos de cache es `IExpedienteCacheAsyncPublisher`. Su implementacion concreta con MassTransit es `MassTransitExpedienteCacheAsyncPublisher`, ubicada en Infrastructure.

La abstraccion de Application para ejecutar esos trabajos es `IExpedienteCacheAsyncProcessor`. El consumer `CachearDetalleExpedienteConsumer` pertenece a Infrastructure porque depende de MassTransit, pero no contiene regla de negocio: solo adapta el mensaje `CachearDetalleExpedienteV1` y delega en `IExpedienteCacheAsyncProcessor`.

La cola inicial configurada es:

```text
gdeba.cachear-detalle-expediente
```

Esta decision evita desperdiciar respuestas grandes de GDEBA sin poner al usuario a esperar la hidratacion completa de cache. El Worker es solo el host que mantiene vivo MassTransit; la logica reutilizable de consolidacion sigue estando en Application y Domain.

## 4. Camino de una Request

Los endpoints principales implementados para expedientes son:

```http
GET /api/gdeba/expedientes/{numeroExpediente}/cabecera
GET /api/gdeba/expedientes/{numeroExpediente}/documentos
GET /api/gdeba/expedientes/{numeroExpediente}/adjuntos
GET /api/gdeba/expedientes/{numeroExpediente}/pases
GET /api/gdeba/expedientes/{numeroExpediente}/relaciones
GET /api/gdeba/expedientes/{numeroExpediente}/completo
GET /api/gdeba/expedientes/{numeroExpediente}/detalle
GET /api/gdeba/expedientes/{numeroExpediente}/movimientos
GET /api/gdeba/expedientes/{numeroExpediente}/sin-cache
GET /api/gdeba/estadisticas/expedientes-por-trata
GET /api/gdeba/cuotas?fecha=YYYY-MM-DD
```

`GET /api/gdeba/expedientes/{numeroExpediente}/completo` acepta
`mostrarPases` como parametro opcional. Por defecto es `false` y omite de la
coleccion documental las actuaciones `PV`, que se presentan separadamente como
pases. El filtro afecta solamente la proyeccion HTTP; no excluye datos de la
consolidacion local del expediente.

El endpoint `/sin-cache` es una consulta directa contra GDEBA y no representa la consulta funcional normal del proxy con politica de cache.

El endpoint de estadisticas de expedientes por trata es una lectura local sobre
expedientes ya persistidos. No ejecuta sincronizacion, no consulta GDEBA y no
consume cuota. Devuelve totales agrupados por trata y acepta filtros opcionales
por `codigoTrata`, `fechaDesde`, `fechaHasta` y `estado`.

El flujo conceptual de estadisticas es:

```text
Request HTTP
  -> EstadisticasController
  -> IEstadisticasService
  -> EstadisticasService
  -> IEstadisticasReadStore
  -> EstadisticasReadStore
  -> URF SelectSqlAsync
  -> dbo.fn_EstadisticaExpedientesPorTrata
  -> Response HTTP
```

El flujo conceptual es:

```text
Request HTTP
  -> ApplicationIdentificationMiddleware
  -> ExpedientesController
  -> IExpedienteService
  -> ExpedienteService
  -> IGdebaExpedienteGateway
  -> IAuditoriaService
  -> Response HTTP
```

### 4.1 Entrada por Middleware

Antes de llegar al controlador, la request pasa por `ApplicationIdentificationMiddleware`.

Este middleware lee el header:

```http
X-Application-Id
```

Si el header existe, guarda el identificador de la aplicacion en `ICurrentApplicationAccessor`. Eso permite que mas adelante el servicio de aplicacion o la auditoria sepan que aplicacion interna hizo la solicitud.

Actualmente este header solo identifica. No autoriza ni bloquea.

### 4.2 Entrada al Controlador

Luego la request llega a `ExpedientesController`.

El controlador no implementa logica de integracion. Solo traduce HTTP hacia un caso de uso:

```csharp
var result = await _expedienteService.ConsultarDetalleAsync(
    new ConsultarExpedienteDetalladoRequest(numeroExpediente, forceRefresh),
    cancellationToken);
```

Esta separacion es importante. El controlador no debe saber si existe SOAP, fake, cache, auditoria o SQL Server. Su responsabilidad es actuar como adaptador HTTP.

### 4.3 Servicio de Aplicacion

`ExpedienteService` coordina los casos de uso actuales de expediente.

En terminos simples hace esto:

1. Convierte el texto recibido en un `NumeroGdebaCompleto`.
2. Invoca `IGdebaExpedienteGateway`.
3. Registra auditoria.
4. Devuelve un resultado con informacion de fuente y fecha.

El gateway puede ser fake o SOAP real segun `GatewayMode`. El controlador no cambia cuando se reemplaza la implementacion.

### 4.4 Gateway GDEBA

`IGdebaExpedienteGateway` representa la necesidad de consultar expedientes en GDEBA.

La implementacion actual puede ser:

- `FakeGdebaExpedienteGateway`
- `SoapGdebaExpedienteGateway`

La eleccion no se hace editando el controlador ni el servicio de aplicacion. Se hace por configuracion mediante `GatewayMode`.

### 4.5 Morfologia de ConsultarDetalle

El metodo `ConsultarDetalleAsync`, implementado en `ExpedienteService`, representa la consulta bajo demanda de datos detallados del expediente. En esta operacion se invoca `consultarExpedienteDetallado`, que puede devolver cabecera, documentos, relaciones y adjuntos.

Como esa respuesta puede contener colecciones grandes, el endpoint no debe bloquear la respuesta al usuario esperando que toda la informacion sea consolidada en cache. La regla definida es: responder con la cabecera liviana y publicar un mensaje para que el Worker procese la cache completa del detalle.

Esta operacion no consulta movimientos. La decision es intencional: si el endpoint no va a devolver historial de pases, no debe demorar la respuesta esperando una llamada adicional a GDEBA. Los movimientos se resuelven mediante un endpoint propio, apoyado tambien por cache.

Esta lectura en tres niveles permite entender el metodo sin entrar directamente al codigo fuente. El primer nivel muestra la forma general, el segundo explica el flujo funcional y el tercero expresa el pseudocodigo operativo que deberia mantenerse como referencia al evolucionar la implementacion.

#### Nivel 1 - Morfologia General

```text
ConsultarDetalle
    Preparar
    Evaluar cache
    Consultar GDEBA si hace falta
    Publicar cache pesada o aplicar fallback
    Auditar
    Persistir
    Responder
```

#### Nivel 2 - Flujo Funcional

```text
ConsultarDetalle

    Preparar consulta
        - normalizar numero de expediente
        - buscar expediente local
        - preparar contexto de respuesta

    Evaluar cache
        - si el cache local esta completo y vigente, responder desde cache
        - si se solicita refresco forzado, no responder desde cache aunque este vigente

    Consultar GDEBA
        - consultar solo cuando no se puede responder desde cache

    Publicar cache pesada o aplicar fallback
        - si GDEBA devuelve detalle, publicar mensaje para cachear documentos, relaciones y adjuntos
        - la respuesta inmediata se arma con cabecera liviana
        - si GDEBA no devuelve detalle pero existe expediente local, responder con fallback cache
        - si GDEBA no devuelve detalle y no existe expediente local, responder sin datos

    Auditar
        - registrar aplicacion consumidora, operacion, recurso, ambiente, fuente y resultado

    Persistir
        - guardar auditoria de la consulta inmediata
        - la consolidacion pesada de cache queda a cargo del Worker

    Responder
        - devolver cabecera del expediente cuando exista
        - informar fuente de respuesta
        - informar fecha de resolucion
        - informar fecha de cache cuando corresponda
```

#### Nivel 3 - Pseudocodigo

```text
ConsultarDetalle(request)

    PrepararConsulta()

    if PuedeResponderDesdeCache()
        ResolverDesdeCache()
    else
        detalle = ConsultarGdeba()

        if detalle existe
            SolicitarCacheDetalleAsync()
            ResolverCabeceraDesdeGdeba()
        else
            if ExisteExpedienteLocal()
                MarcarErrorActualizacion()
                ResolverDesdeFallbackCache()
            else
                ResolverSinDatos()

    RegistrarAuditoria()
    GuardarCambios()
    DevolverResultado()
```

La regla importante es que la respuesta HTTP no queda a la cola del procesamiento pesado de colecciones. `ExpedienteService` solicita el trabajo asincronico mediante `IExpedienteCacheAsyncPublisher`; MassTransit publica `CachearDetalleExpedienteV1` y el consumer delega la consolidacion en `IExpedienteCacheAsyncProcessor`.

### 4.6 Morfologia de ConsultarMovimientos

El metodo `ConsultarMovimientosAsync`, implementado tambien en `ExpedienteService`, resuelve el historial de pases o movimientos del expediente. Esta informacion proviene del metodo GDEBA `buscarHistorialPasesExpediente` y tiene una importancia operativa central para el seguimiento del tramite.

La politica inicial definida para movimientos es diaria. Si los movimientos fueron sincronizados correctamente dentro de la vigencia configurada, el proxy puede responder desde cache. Si no existe cache vigente, o si la solicitud usa `forceRefresh=true`, se consulta GDEBA y se consolida nuevamente el historial local.

#### Nivel 1 - Morfologia General

```text
ConsultarMovimientos
    Preparar
    Evaluar cache de movimientos
    Consultar GDEBA si hace falta
    Consolidar movimientos o aplicar fallback
    Auditar
    Persistir
    Responder
```

#### Nivel 2 - Flujo Funcional

```text
ConsultarMovimientos

    Preparar consulta
        - normalizar numero de expediente
        - buscar expediente local
        - preparar contexto de respuesta

    Evaluar cache de movimientos
        - si el historial local esta completo y vigente, responder desde cache
        - si se solicita refresco forzado, no responder desde cache aunque este vigente

    Consultar GDEBA
        - consultar buscarHistorialPasesExpediente solo cuando no se puede responder desde cache

    Consolidar o aplicar fallback
        - si GDEBA devuelve historial, consolidar movimientos en el expediente local
        - si GDEBA no devuelve historial pero existe expediente local, responder con fallback cache
        - si GDEBA no devuelve historial y no existe expediente local, responder sin datos

    Auditar
        - registrar aplicacion consumidora, operacion, recurso, ambiente, fuente y resultado

    Persistir
        - guardar movimientos, estado de cache y auditoria en una unica unidad de trabajo

    Responder
        - devolver movimientos cuando existan
        - informar fuente de respuesta
        - informar fecha de resolucion
        - informar fecha de cache cuando corresponda
```

#### Nivel 3 - Pseudocodigo

```text
ConsultarMovimientos(request)

    PrepararConsulta()

    if PuedeResponderMovimientosDesdeCache()
        ResolverMovimientosDesdeCache()
    else
        historial = ConsultarHistorialGdeba()

        if historial existe
            ConsolidarMovimientos()
            ActualizarEstadoCacheHistorial()
            ResolverDesdeGdeba()
        else
            if ExisteExpedienteLocal()
                MarcarErrorActualizacionHistorial()
                ResolverDesdeFallbackCache()
            else
                ResolverSinDatos()

    RegistrarAuditoria()
    GuardarCambios()
    DevolverResultado()
```

La separacion entre `ConsultarDetalle` y `ConsultarMovimientos` no significa que existan dos expedientes distintos. El aggregate root sigue siendo `Expediente`. Lo que se separa es la estrategia de abastecimiento y frescura de datos, porque GDEBA expone la informacion detallada/documental y el historial de pases mediante operaciones diferentes.

## 5. Regla Principal de Diseño

La regla principal es:

> Los casos de uso del proxy deben depender de interfaces, no de implementaciones externas.

Esto significa:

- Application no debe construir XML SOAP.
- Application no debe leer `appsettings.json`.
- Application no debe depender de clases de Infrastructure.
- API no debe llamar directamente a clases SOAP.
- Infrastructure puede implementar interfaces definidas por Application.

Este criterio permite que el proxy pueda cambiar internamente sin afectar a las aplicaciones consumidoras.

Por ejemplo, si hoy se usa SOAP y mañana GDEBA ofrece REST, deberia agregarse o reemplazarse una implementacion en Infrastructure, pero el endpoint interno deberia mantenerse estable.

## 6. Configuracion GDEBA

La seccion `Gdeba` del `appsettings.json` concentra la configuracion de integracion.

La estructura actual es:

```json
"Gdeba": {
  "CurrentEnvironment": "HML",
  "GatewayMode": "Fake",
  "Environments": {
    "HML": {
      "Jwt": { },
      "Soap": { }
    },
    "PROD": {
      "Jwt": { },
      "Soap": { }
    }
  }
}
```

### 6.1 CurrentEnvironment

`CurrentEnvironment` define que ambiente esta activo.

Valores previstos:

```text
HML
PROD
```

Esto no es decorativo. Es necesario porque HML y PROD tienen endpoints distintos.

Antes de esta separacion, existia el riesgo de cambiar el ambiente a PROD pero seguir apuntando a endpoints HML. Por eso se reestructuro la configuracion para que cada ambiente tenga su propio bloque.

### 6.2 GatewayMode

`GatewayMode` define que implementacion concreta se usara para hablar con GDEBA.

Valores previstos:

```text
Fake
Soap
Rest
```

Actualmente:

- `Fake` funciona y devuelve una respuesta simulada.
- `Soap` esta reservado pero aun no implementa el consumo real.
- `Rest` esta reservado para una evolucion futura.

Esto permite cambiar comportamiento sin editar codigo. Por ejemplo:

```json
"GatewayMode": "Fake"
```

puede cambiarse a:

```json
"GatewayMode": "Soap"
```

cuando la implementacion SOAP real este disponible.

### 6.3 Environments

`Environments` contiene la configuracion especifica de cada ambiente.

Ejemplo HML:

```json
"HML": {
  "Soap": {
    "ConsultaExpedienteWsdl": "https://iop.hml.gba.gob.ar/servicios/GDEBA/1/SOAP/consultaExpediente?wsdl"
  }
}
```

Ejemplo PROD:

```json
"PROD": {
  "Soap": {
    "ConsultaExpedienteWsdl": "https://iop.gba.gob.ar/servicios/GDEBA/1/SOAP/consultaExpediente?wsdl"
  }
}
```

Esta separacion permite agregar diferencias por ambiente sin duplicar codigo.

## 7. Por Que Existe IGdebaExecutionContext

El servicio de aplicacion necesita registrar auditoria indicando el ambiente usado. Pero Application no deberia depender de `GdebaOptions`, porque `GdebaOptions` es una clase de configuracion ubicada en Infrastructure.

Para resolver eso se agrego:

```csharp
public interface IGdebaExecutionContext
{
    AmbienteGdeba Ambiente { get; }
    string EnvironmentName { get; }
}
```

Application depende de esta interfaz. Infrastructure implementa la interfaz leyendo `GdebaOptions`.

Esto evita hardcodear:

```csharp
AmbienteGdeba.Hml
```

en los casos de uso.

Tambien evita que Application lea directamente configuracion tecnica.

### 7.1 Ambiente vs EnvironmentName

Hay dos representaciones del ambiente:

```csharp
AmbienteGdeba Ambiente
string EnvironmentName
```

`EnvironmentName` es la clave textual de configuracion, por ejemplo:

```text
HML
PROD
```

`Ambiente` es el enum interno:

```csharp
AmbienteGdeba.Hml
AmbienteGdeba.Prod
```

La razon de tener ambos es practica:

- El string sirve para buscar configuracion en `Environments`.
- El enum sirve para auditoria y logica interna tipada.

Si el nombre `EnvironmentName` resulta confuso, puede renombrarse a `EnvironmentKey` o `AmbienteKey` en una mejora posterior.

## 8. Inyeccion de Dependencias

La composicion de dependencias se hace en `Program.cs`, pero los registros se agrupan en metodos de extension.

En la API:

```csharp
builder.Services.AddApplication(builder.Configuration);
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddGdebaIntegration(builder.Configuration);
```

Esto mantiene el `Program.cs` limpio y permite que el Worker reutilice el mismo esquema.

### 8.1 AddApplication

Registra casos de uso propios de Application y servicios transversales cuya implementacion pertenece a Application.

Ejemplo:

```csharp
services.AddScoped<IExpedienteService, ExpedienteService>();
```

Tambien registra `IAuditoriaService` segun la configuracion `Auditoria:Mode`:

- `InMemory`: implementacion simple por logging.
- `Persisted`: implementacion persistida usando abstracciones URF.

Esta capa no registra implementaciones tecnicas de GDEBA. Cuando usa persistencia, debe hacerlo mediante abstracciones de aplicacion/URF, no tomando dependencia directa de `DbContext`.

### 8.2 AddInfrastructure

Registra servicios tecnicos generales.

Actualmente:

- `ICurrentApplicationAccessor`
- `DbContext`
- `IUnitOfWork`
- `IRepository<>`
- `ITrackableRepository<>`

Los registros de EF Core/URF se activan cuando existe la connection string `ProxyGdeba`.

No registra el gateway GDEBA. Eso se separo para que el modo de integracion sea configurable.

### 8.3 AddGdebaIntegration

Registra la integracion GDEBA segun configuracion.

Lee:

```json
Gdeba:GatewayMode
```

Y decide:

```csharp
Fake -> FakeGdebaExpedienteGateway
Soap -> SoapGdebaExpedienteGateway
Rest -> no implementado
```

Tambien valida que exista configuracion para el ambiente seleccionado.

## 9. Middleware de Identificacion de Aplicacion

El middleware `ApplicationIdentificationMiddleware` es una pieza transversal del pipeline HTTP.

No hereda de una clase base ni implementa una interfaz porque ASP.NET Core reconoce middlewares por convencion:

- Constructor con `RequestDelegate`.
- Metodo publico `Invoke` o `InvokeAsync`.
- Primer parametro `HttpContext`.

Su responsabilidad actual es leer:

```http
X-Application-Id
```

y guardar ese valor en:

```csharp
ICurrentApplicationAccessor.Current
```

Esto permite que la auditoria registre que aplicacion interna hizo el pedido.

### 9.1 Que hace hoy

Hoy identifica.

Si llega:

```http
X-Application-Id: obras
```

la auditoria puede asociar la solicitud a la aplicacion consumidora:

```text
AplicacionConsumidora.Codigo = obras
```

### 9.2 Que no hace todavia

Hoy no autoriza.

Eso significa que no rechaza pedidos si falta el header y tampoco valida una clave secreta.

En una etapa posterior puede evolucionar a:

- Exigir `X-Application-Id`.
- Exigir `X-Api-Key`.
- Validar contra base local.
- Validar permisos por operacion.
- Integrar con un servicio troncal de seguridad.

La decision de hacerlo primero como identificacion blanda permite avanzar con auditoria sin mezclar todavia una politica de seguridad que no esta completamente definida.

### 9.3 Acceso humano mediante DVBA-Auth

La identificacion tecnica de una aplicacion consumidora y la identidad de un
usuario humano son conceptos diferentes.

Para la primera interfaz de consulta se decidio integrar el proxy con el
servicio institucional `DVBA-Auth`. Ese sistema utiliza ASP.NET Core Identity y
mantiene usuarios, roles, aplicaciones y la asignacion contextual usuario, rol
y aplicacion. La aplicacion institucional se llama `Expedientes`; los recursos
administrativos exigen el rol `Admin`.

El flujo objetivo es:

```text
Angular -> DVBA-Auth durante la autenticacion
DVBA-Auth -> Angular con el JWT institucional
Angular -> Proxy con JWT Bearer en las consultas posteriores
Proxy -> validacion del token y politicas de autorizacion
```

El proxy no debe crear tablas locales de Identity ni administrar contrasenas.
Cuando necesite relacionar recientes, seguimientos o auditoria con una persona,
utilizara el identificador institucional estable informado por el token.

El codigo observado en Obras confirma validacion JWT Bearer, una politica
global basada en `AppAccess`, `ClaimTypes.Role` y una transformacion de claims
dependiente del nombre de aplicacion. El proxy valida actualmente issuer,
audience, expiracion y firma. La politica general exige `AppAccess=Expedientes`;
la politica administrativa exige ademas el rol `Admin`. La prueba con un token
real debe confirmar el formato efectivo de esos claims.

No se debe confundir:

- `DVBA-Auth.Applications`: aplicaciones a las que puede acceder un usuario.
- `AplicacionConsumidora`: consumidor tecnico identificado por el proxy para
  auditoria, origen y cuotas.

La especificacion operativa y los criterios de prueba se encuentran en
`docs/09-autenticacion-expedientes.md`.

## 10. Auditoria

La auditoria inicial se diseña como una preocupacion transversal.

Los elementos actuales son:

- `RegistroAuditoria` en Domain.
- `IAuditoriaService` en Application.
- `InMemoryAuditoriaService` en Application.
- `PersistedAuditoriaService` en Application.

La implementacion se elige por configuracion:

```json
"Auditoria": {
  "Mode": "Persisted"
}
```

`InMemory` permite registrar en logs sin persistir. `Persisted` persiste mediante URF y relaciona cada registro con `AplicacionConsumidora`.

Los casos de uso de `ExpedienteService` registran:

- Aplicacion consumidora.
- Operacion.
- Recurso consultado.
- Ambiente GDEBA.
- Fuente de respuesta.
- Resultado.
- Fecha.

La persistencia ya esta modelada, pero queda pendiente generar/aplicar migraciones y ajustar detalles operativos de auditoria cuando se definan duracion, correlation id y errores normalizados.

### 10.1 Por Que Auditoria No Esta en el Controller

La auditoria no deberia depender del controlador. Si manana el mismo caso de uso se ejecuta desde un Worker, desde una cola o desde otro endpoint, tambien deberia poder auditarse.

Por eso la auditoria se invoca desde Application.

### 10.2 Que Falta Mejorar

Faltan aspectos importantes:

- Duracion de la llamada.
- Correlation Id.
- Error normalizado.
- Enmascaramiento de datos sensibles.
- Identificacion robusta de aplicacion.

## 11. Fake, SOAP y REST

La existencia de `FakeGdebaExpedienteGateway` no es un detalle menor. Es una decision practica para poder avanzar con la arquitectura sin depender inmediatamente de GDEBA.

El fake permite:

- Probar controladores.
- Probar inyeccion de dependencias.
- Probar middleware.
- Probar auditoria.
- Probar respuesta de API.
- Desarrollar frontend o consumidores internos sin tener SOAP listo.

La implementacion SOAP de expediente vive en `SoapGdebaExpedienteGateway`. Actualmente cubre `consultarExpedienteDetallado` y `buscarHistorialPasesExpediente`, obtiene JWT mediante `GdebaJwtTokenProvider`, arma el envelope SOAP en Infrastructure, parsea la respuesta XML y registra la invocacion para control de cuotas.

La implementacion SOAP documental vive en `SoapGdebaDocumentoGateway` y cubre `buscarDetallePorNumero`.

La API y Application no deberian cambiar por ese reemplazo.

## 12. Como Agregar un Nuevo Metodo GDEBA

Supongamos que se quiere agregar:

```text
buscarDatosExpedientePorCodigosTrata
```

No conviene empezar creando directamente un controlador que arme XML.

El flujo recomendado es:

### Paso 1: Definir el Caso de Uso en Application

Crear una interfaz, por ejemplo:

```csharp
public interface IConsultarHistorialPasesService
{
    Task<ConsultarHistorialPasesResult> ConsultarAsync(
        ConsultarHistorialPasesRequest request,
        CancellationToken cancellationToken);
}
```

### Paso 2: Definir DTOs Internos

Crear modelos internos que representen lo que el proxy quiere devolver, no necesariamente la forma exacta del XML SOAP.

Por ejemplo:

```csharp
public sealed record PaseExpedienteDto(
    DateTimeOffset? FechaOperacion,
    string? TipoOperacion,
    string? Motivo,
    string? Usuario);
```

### Paso 3: Extender el Gateway

Agregar una operacion a un gateway existente o crear uno nuevo:

```csharp
public interface IGdebaExpedienteGateway
{
    Task<IReadOnlyList<PaseExpedienteDto>> BuscarHistorialPasesAsync(
        NumeroGdebaCompleto numero,
        CancellationToken cancellationToken);
}
```

### Paso 4: Implementar Fake

Agregar una respuesta simulada en el fake para poder probar el endpoint sin SOAP real.

### Paso 5: Implementar SOAP Real

Implementar la llamada real en Infrastructure.

Alli deben resolverse:

- Envelope SOAP.
- Namespaces.
- Headers.
- JWT.
- `Content-Type: application/xml; charset=UTF-8`.
- Faults SOAP.
- Parseo de respuesta.

### Paso 6: Crear Endpoint

Agregar un controlador o accion:

```http
GET /api/gdeba/expedientes/{numero}/historial-pases
```

El controlador solo debe llamar al servicio de Application.

### Paso 7: Auditoria y Cache

Definir que se audita y si corresponde cachear la respuesta.

Para historial de pases, probablemente haya que cachear con TTL corto o medio, porque puede cambiar durante la tramitacion.

## 13. Donde Va Cada Cosa

Esta tabla sirve como regla practica:

| Necesidad | Proyecto recomendado |
|---|---|
| Nuevo endpoint HTTP | Api |
| Nuevo caso de uso | Application |
| Nueva interfaz de servicio externo | Application |
| Implementacion SOAP | Infrastructure |
| Implementacion fake | Infrastructure |
| Entidad o regla conceptual del proxy | Domain |
| Repositorio SQL Server | Infrastructure |
| Configuracion de endpoints GDEBA | appsettings + Infrastructure |
| Middleware HTTP | Api |
| Auditoria persistida | Application, usando abstracciones URF y entidades de Domain |
| Cache persistida | Domain + Infrastructure/Persistence, usando EF Core/URF |

## 14. Cosas Que Deben Evitarse

### 14.1 No Poner SOAP en Controllers

Los controladores no deben construir XML, manejar WSDL ni interpretar faults SOAP.

Si eso ocurre, la API queda acoplada a GDEBA y se pierde el beneficio del proxy como capa estable.

### 14.2 No Inyectar GdebaOptions en Application

Application no deberia depender de `GdebaOptions` porque esa clase pertenece a Infrastructure.

Si Application necesita saber el ambiente, debe usar `IGdebaExecutionContext`.

### 14.3 No Hardcodear HML o PROD

El ambiente debe venir de configuracion.

Hardcodear:

```csharp
AmbienteGdeba.Hml
```

en un caso de uso genera errores cuando se cambie a PROD.

### 14.4 No Usar Repository Para GDEBA

Repository debe reservarse para persistencia local.

GDEBA es un sistema externo, por eso se usa Gateway o Adapter.

### 14.5 No Exponer SOAP Crudo en la API Interna

El proxy no debe ser un pasamanos generico de XML.

Debe exponer operaciones internas conocidas, autorizadas y auditables.

## 15. Estado Tecnico Actual

Actualmente esta implementado:

- Solucion .NET 8.
- Proyectos separados.
- API con controladores clasicos.
- Worker con consumers de mensajeria y enriquecimiento documental programado.
- Middleware `X-Application-Id`.
- Configuracion GDEBA por ambiente.
- Selector de gateway por `GatewayMode`.
- Gateways fake y SOAP para expediente.
- Gateways fake y SOAP para consulta documental `buscarDetallePorNumero`.
- Auditoria configurable `InMemory`/`Persisted`.
- Control de cuotas e invocaciones GDEBA, incluyendo origen `WorkerProgramado`.
- Modelo persistente inicial para expedientes, movimientos, documentos, archivos locales, tratas, cache control, aplicaciones consumidoras y auditoria.
- EF Core con `ProxyGdebaDbContext` y configuraciones explicitas.
- URF para `Repository`, `TrackableRepository` y `UnitOfWork`.
- `.gitignore` para Visual Studio y .NET.
- Primera version de comportamiento de aggregate roots mediante clases parciales, sin mover las entidades existentes.
- Enriquecimiento de `DocumentoGdeba` con metadata e historial documental.

### 15.1 Aggregate Roots Mediante Partials

Para mantener la estructura actual de entidades y conservar simple la persistencia con EF Core/URF, el comportamiento inicial de los aggregate roots se implementa con clases parciales.

La entidad principal permanece en su ubicacion actual. Por ejemplo, `Expediente` sigue en `Domain/Entities/Gdeba/Expediente.cs`. El comportamiento del aggregate root se agrega en `Domain/AggregateRoots/Expediente.AggregateRoot.cs`, usando el mismo namespace y la misma clase parcial.

Esto permite que repositorios, `DbContext` y configuraciones EF sigan trabajando con `Expediente` y `DocumentoGdeba`, mientras la logica propia del agregado queda separada visualmente del estado persistente.

En esta primera version se consideran aggregate roots:

- `Expediente`, para la vista local/cacheada del expediente GDEBA, deteccion de documentos, relaciones, adjuntos y control de cache.
- `DocumentoGdeba`, para metadata documental, enriquecimiento y futura descarga/cache documental.
- `TemaExpediente`, para administrar la clasificacion institucional de codigos de trata.
- `PerfilUsuario`, para el usuario GDEBA personal, los seguimientos de expedientes y el alta, edicion y baja de las alertas documentales.
- `AlertaDocumental`, para las coincidencias de una alerta documental: las registra el detector cuando una consulta trae un documento nuevo para el proxy que cumple sus criterios (tipo documental obligatorio, por sigla (`RS`: todas las resoluciones) o por tipo especifico del catalogo (`ACMED`: acta de medicion); trata y usuario generador opcionales; solo documentos cuya fecha de creacion en GDEBA, la firma, sea del dia de la ultima activacion de la alerta o posterior, `AlertaDocumental.FechaActivacion`: al crearla es el dia de creacion y al reactivar una alerta pausada pasa a ser el dia de la reactivacion, asi lo firmado mientras estuvo pausada no se avisa; editar los criterios de una alerta activa no mueve el corte), y la pantalla de alertas le pide marcar vista la coincidencia que la persona abre (expediente o PDF), un conjunto elegido o todas las de un rango de deteccion. Las coincidencias no se podan: desde el 13/11/2026 la pantalla separa novedades e historico. Novedades (solapa "Ultimas alertas", tarjetas por dia de deteccion y, dentro de cada alerta, por fecha del documento de la mas reciente a la mas antigua) es lo detectado hoy, visto o no, mas lo no revisado de los ultimos `AlertasDocumentales:DiasNovedadesSinRevisar` dias (5 por defecto, `appsettings.json` de la Api); el historico (solapa "Historico de alertas", al lado de "Ultimas alertas" dentro de la misma tarjeta; grilla agrupada por alerta con el esquema de los expedientes caratulados por trata en estadisticas: una fila por alerta con sus cantidades, `historico/resumen`, y al desplegarla sus documentos, `historico` con `AlertaId`) es el complemento exacto: lo ya revisado de dias anteriores y lo que quedo sin revisar mas alla de esa ventana, que conserva su marca y se puede marcar por seleccion o todo junto. El badge del menu y el contador de cada alerta cuentan solo lo no revisado de las novedades; el historico tiene su propio contador. La regla la evalua `AlertaDocumentalService` con el dia calendario del servidor. La coincidencia es una por documento y alerta: una resolucion vinculada a tres expedientes genera una sola, ligada internamente al vinculo donde se detecto. Al listar, el expediente principal es el de origen, aproximado por la vinculacion mas antigua entre las que el proxy conoce (un documento se vincula primero donde se produce), y los demas se informan como "tambien en". El detector (`IDetectorCoincidenciasAlertaDocumental`) participa de la unidad de trabajo que consolida los documentos del expediente en `ExpedienteService`, asi la coincidencia nace junto con el vinculo sin importar quien lo trajo (consulta interactiva, refresco manual o worker). Evalua solo los documentos nuevos para el proxy: aquellos cuya fecha de creacion se conoce en esa consolidacion (bandera transitoria `DocumentoGdeba.FechaCreacionRecienConocida`). Un documento avisa una sola vez, la primera vez que el proxy lo ve con su fecha, este en el expediente que este; un documento ya conocido que aparece vinculado a otro expediente no es novedad. Hasta el 18/12/2026 se evaluaba todo vinculo nuevo, y una resolucion de noviembre volvio a avisar en diciembre al vincularse a otro expediente porque no tenia aviso previo (la alerta habia estado pausada). El detalle de GDEBA lista los documentos solo por numero, y la fecha de creacion, la de vinculacion y el generador llegan con el historial de pases, una consulta despues, que es cuando se puede decidir. El tipo especifico de cada documento lo informa el historial de pases; el detalle solo deja la sigla, por eso `DocumentoGdeba.RegistrarMetadataParcial` no pisa un tipo especifico ya conocido con la sigla. No dispara consultas a GDEBA ni guarda por su cuenta. Corre despues de `RegistrarCambiosExpediente` (el `ApplyChanges` del expediente) y antes del unico `SaveChanges`: `ApplyChanges` de TrackableEntities desacopla y vuelve a acoplar cada nodo del grafo del expediente, y al desacoplar un vinculo EF Core suelta las entidades `Added` que dependen de el por una relacion requerida, con lo que una coincidencia registrada antes de ese paso se perdia sin error (verificado con el log de ChangeTracking de EF el 30/10/2026).
- `EjecucionWorker`, para el registro de una corrida de worker y sus resultados.

No se crean clases independientes llamadas `ExpedienteAggregateRoot` ni se reorganiza el directorio `Entities`. El aggregate root es la propia entidad principal.

En Application, las operaciones de expediente se exponen mediante un unico `IExpedienteService`. Esto evita replicar la granularidad de los metodos SOAP en clases de caso de uso separadas y mantiene un unico punto de entrada funcional para consultas de expediente, detalle, historial y futuras sincronizaciones por trata.

### 15.3 Estadisticas Locales

El modulo de estadisticas se modela como una capacidad general, no como una
operacion propia de expedientes ni de tratas. La primera estadistica implementada
es `ObtenerTotalesExpedientesPorTrataAsync`, que devuelve totales de expedientes
agrupados por trata.

Componentes iniciales:

- `EstadisticasController`: expone el endpoint HTTP.
- `IEstadisticasService` y `EstadisticasService`: caso de uso de Application.
- `IEstadisticasReadStore` y `EstadisticasReadStore`: lectura local mediante
  URF.
- `EstadisticaExpedientesPorTrataReadModel`: modelo tecnico de lectura.
- `dbo.fn_EstadisticaExpedientesPorTrata`: funcion SQL Server que calcula el
  agregado.

El endpoint inicial es:

```http
GET /api/gdeba/estadisticas/expedientes-por-trata
```

La carga local puntual que alimenta esta estadistica se expone separadamente:

```http
POST /api/gdeba/expedientes/por-trata?codigoTrata=COMP0027&estadoDestino=Tramitación
```

La operacion completa de descubrimiento de una trata se expone por separado:

```http
POST /api/gdeba/expedientes/por-trata/descubrir?codigoTrata=COMP0027
```

`DescubrirExpedientesPorTrataAsync` consulta `EstadosExpedienteGdeba` y ejecuta
una incorporacion independiente por cada estado habilitado, en orden de
prioridad. La tabla es un catalogo configurable: comienza con los estados
verificados `Iniciación`, `Tramitación`, `Comunicación`, `Guarda Temporal`,
`Ejecución` y `Pendiente Iniciación`, pero admite incorporar los demas estados
GDEBA sin cambios de codigo. `Expediente.EstadoActual` conserva el texto
externo efectivamente recibido y no se reemplaza por una clave foranea.

La operacion interna `IncorporarExpedientesPorTrataAsync` invoca una sola vez
`buscarDatosExpedientePorCodigosTrata`, obtiene los codigos de reparticion
distintos de `TratasHabilitadasVialidad` y conserva solo los expedientes cuyo
numero GDEBA pertenece a ese conjunto. La tabla de tratas habilitadas se usa
solo como fuente local de autorizacion: no se crea ni se actualiza durante la
operacion. La incorporacion actualiza solamente la asociacion de trata y el
estado actual del expediente; no marca detalle ni historial como frescos,
porque esa respuesta no contiene su informacion completa.
Para un expediente existente solo se registra una actualizacion si cambio la
trata asignada o el estado recibido; los existentes sin diferencias se
informan como `SinCambios` y no se escriben nuevamente.

Los filtros son opcionales:

```http
GET /api/gdeba/estadisticas/expedientes-por-trata?codigoTrata=...&fechaDesde=YYYY-MM-DD&fechaHasta=YYYY-MM-DD&estado=...
```

Reglas de filtros:

- Si `codigoTrata` no se informa, se incluyen todas las tratas.
- Si `fechaDesde` no se informa, no se aplica limite inferior.
- Si `fechaHasta` no se informa, no se aplica limite superior.
- Si `estado` no se informa, se incluyen todos los estados.
- `fechaHasta` se transforma en limite exclusivo del dia siguiente para incluir
  todo el dia solicitado sin aplicar funciones sobre la columna
  `FechaCaratulacion`.

La respuesta informa los filtros aplicados y, para cada trata, el desglose por
estado. El total general es la suma de las tratas devueltas y el total de cada
trata es la suma de sus estados. No se requiere una segunda llamada para
mostrar ambos niveles.

La consulta agregada se resuelve en SQL Server mediante:

```sql
dbo.fn_EstadisticaExpedientesPorTrata(
    @CodigoTrata,
    @FechaDesde,
    @FechaHastaExclusiva,
    @Estado)
```

Esta funcion se crea por migracion EF Core y no representa una tabla funcional
del dominio. Su resultado se mapea con un read model keyless configurado con
`HasNoKey()` y `ToView(null)`, para que URF pueda ejecutar la lectura mediante
`SelectSqlAsync` sin materializar expedientes.

#### Expedientes modificados en un rango

El bloque por fecha de la pantalla de estadisticas muestra, ademas de los
caratulados, los expedientes modificados en el mismo rango:

```http
GET /api/gdeba/estadisticas/expedientes-modificados-por-trata?fechaDesde=YYYY-MM-DD&fechaHasta=YYYY-MM-DD
GET /api/gdeba/estadisticas/expedientes-modificados?codigoTrata=...&fechaDesde=YYYY-MM-DD&fechaHasta=YYYY-MM-DD
```

El primero devuelve los totales por trata con la misma forma que
`expedientes-por-trata`; el segundo, los expedientes de una trata (tope 2000,
del modificado mas reciente al mas antiguo), y se pide al desplegar la fila.

Un expediente cuenta como modificado en el rango cuando su
`FechaModificacionGdeba` (la ultima modificacion que GDEBA informa en la
busqueda por trata y estado del descubrimiento) cae dentro y no fue caratulado
dentro del rango. Lo caratulado en el rango es un expediente nuevo y figura
solo entre los caratulados, asi cada expediente aparece una sola vez. Es una
lectura local por LINQ sobre `Expedientes`; no usa la funcion SQL ni agrega
migracion.

Limites del dato, medidos el 30/12/2026. Son conocimiento interno: por
decision del 30/12/2026 la pantalla no los menciona al usuario mientras se
analiza como cubrirlos.

- Se conserva solo la ultima modificacion: un expediente modificado varias
  veces cuenta en el dia de la ultima. Para la ultima corrida es exacto; en
  rangos anteriores cuenta de menos.
- GDEBA omite `fechaModificacion` en parte de los `datosTarea` (cerca del 10 %
  de una respuesta real de 12.279 expedientes; 6 a 7 % de los expedientes de
  2023 en adelante). No depende de la trata, del estado ni del sistema de
  origen, y parte de esos expedientes tiene pases posteriores a su creacion.
  Esos expedientes nunca figuran como modificados, y por la misma razon el
  refresco por evidencia del detallado no los vuelve a leer: queda pendiente
  definir otra forma de detectar sus cambios.
- Un expediente sin fecha de caratulacion (todavia sin detallar) cuenta como
  modificado, porque no puede figurar entre los caratulados.

La construccion de parametros se realiza desde Application con valores
posiblemente nulos. No se concatena SQL con valores de entrada del usuario. Si un
filtro no viene informado, se envia `DBNull.Value` para que la funcion aplique
la regla `@Parametro IS NULL OR ...`.

El manejo de errores tecnicos de la consulta pertenece al read store. Ante una
falla de SQL Server, URF, permisos, timeout o ausencia de la funcion, el read
store registra el error y lanza una `InvalidOperationException` con mensaje
funcional. Las cancelaciones se propagan mediante `OperationCanceledException`
sin registrarse como error.

Pendiente:

- Completar validacion de clientes SOAP reales contra ambiente GDEBA.
- Migraciones EF Core y creacion efectiva de base SQL Server.
- Servicios de lectura/escritura de cache sobre el modelo persistente.
- Validacion real de aplicaciones consumidoras.
- Tests automatizados.

## 16. Criterio Para Continuar

La recomendacion es avanzar por capacidades verticales pequeñas.

Una capacidad vertical completa deberia incluir:

1. Endpoint interno.
2. Caso de uso en Application.
3. Gateway fake.
4. Auditoria.
5. Configuracion necesaria.
6. Prueba manual o automatizada.
7. Implementacion SOAP real cuando corresponda.

Los dos proximos candidatos naturales son:

- `buscarDatosExpedientePorCodigosTrata`
- `buscarHistorialPasesExpediente`

Ambos son importantes para el problema de sincronizacion, cache y frescura de datos.

## 17. Resumen de la Filosofia Tecnica

La filosofia tecnica de esta solucion puede resumirse asi:

> Las aplicaciones internas deben hablar con una API institucional estable.  
> La API institucional debe ejecutar casos de uso propios del proxy.  
> Los casos de uso deben depender de interfaces.  
> La infraestructura debe resolver los detalles cambiantes de GDEBA.  
> La configuracion debe permitir elegir ambiente e implementacion sin tocar codigo.  
> La auditoria y la identificacion de aplicacion deben ser transversales.

Si se respeta esa regla, el proxy podra crecer sin convertirse en una mezcla de controladores, XML, credenciales, SQL y reglas funcionales ajenas.

## 18. Alcance de Datos de Workers

La planificacion comun de los Workers reside en `Worker_ConfiguracionesProgramadas`.
El alcance de datos no duplica esa tabla: utiliza las configuraciones existentes
por tema y por trata. Para descubrimiento de expedientes, un tema habilitado
aporta sus tratas; una configuracion individual de trata habilitada la incluye
con su prioridad y una configuracion individual deshabilitada la excluye aun
cuando pertenezca a un tema habilitado. Al eliminar esa configuracion individual,
la trata vuelve a heredar la resolucion de sus temas. El enriquecimiento
documental se configura por temas mediante su tabla especifica.

### 18.1 Persistencia De Descubrimiento Por Trata Y Estado

Una ejecucion de descubrimiento de expedientes es el contenedor operativo de la
corrida. Sus unidades de persistencia son las combinaciones `trata + estado`.
Cada combinacion que obtiene respuesta de GDEBA confirma en una unica unidad de
trabajo los expedientes locales, su control operativo, la auditoria funcional y
el resultado asociado al aggregate `EjecucionWorker`, incluidos los expedientes
nuevos de esa combinacion.

La cabecera de `Worker_Ejecuciones` se finaliza despues como resumen. Si una
combinacion posterior falla, las unidades anteriores permanecen completas y
consultables; la cabecera queda en estado `Fallida` para expresar que la corrida
no se completo. El registro tecnico de la invocacion GDEBA permanece separado,
porque describe una llamada externa ya realizada.

Cada expediente detectado por una combinacion trata-estado se persiste con su
`TipoDeteccion`: `Nuevo` (no existia localmente) o `Actualizado` (existia y la
consulta detecto un cambio, tipicamente de estado). Las filas anteriores a esta
distincion quedaron como `Nuevo` por default de migracion; para esas corridas los
actualizados solo existen como contador.

La busqueda por trata y estado informa ademas, por expediente, la fecha de
ultima modificacion en GDEBA. El descubrimiento la anota en
`Expedientes.FechaModificacionGdeba` como dato del expediente (cuando GDEBA lo
toco por ultima vez, no cuando lo consultamos). Un cambio de esa fecha no cuenta
como `Actualizado` ni renueva la vigencia del cache: se registra para validar,
con datos, si refleja movimientos reales y puede reemplazar al vencimiento por
calendario como disparador del refresco del detalle.
