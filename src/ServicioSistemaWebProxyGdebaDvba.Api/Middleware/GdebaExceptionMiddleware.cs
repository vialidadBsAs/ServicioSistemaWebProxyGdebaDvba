using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using ServicioSistemaWebProxyGdebaDvba.Application.Abstractions.Gdeba;
using ServicioSistemaWebProxyGdebaDvba.Application.Transversales.Seguridad.Contracts;

namespace ServicioSistemaWebProxyGdebaDvba.Api.Middleware;

public sealed class GdebaExceptionMiddleware
{
    public const string CodigoUsuarioGdebaRechazado = "PERFIL_USUARIO_GDEBA_RECHAZADO";

    private readonly RequestDelegate _next;
    private readonly ILogger<GdebaExceptionMiddleware> _logger;

    public GdebaExceptionMiddleware(
        RequestDelegate next,
        ILogger<GdebaExceptionMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (Exception ex) when (!context.RequestAborted.IsCancellationRequested && GdebaNoAccesibleException.EsNoAccesible(ex))
        {
            // Este pedido no llego a GDEBA y no tiene copia local desde la cual responder: no es un error devuelto por GDEBA. El motivo
            // tecnico (estado HTTP, servicio de tokens, red) queda en el log y en una extension para diagnostico: al usuario se le dice
            // que pasa y que hacer. La marca de "sin conexion" no se toca aca: la decide el paso de conexion, y solo si la falla se
            // confirma; un pedido que falla solo no deja a todos con la copia local.
            string motivo = GdebaNoAccesibleException.DescribirMotivo(ex);
            _logger.LogWarning(ex, "GDEBA no accesible al atender {Ruta}: {Motivo}.", context.Request.Path, motivo);

            ProblemDetails problem = new()
            {
                Status = StatusCodes.Status503ServiceUnavailable,
                Title = "No se pudo consultar GDEBA",
                Detail = "El pedido no llegó a GDEBA. Volvé a intentar en unos minutos.",
                Instance = context.Request.Path
            };
            problem.Extensions["codigo"] = "GDEBA_NO_ACCESIBLE";
            problem.Extensions["motivoTecnico"] = motivo;

            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            await context.Response.WriteAsJsonAsync(problem, cancellationToken: context.RequestAborted);
        }
        catch (GdebaOperationException ex) when (GdebaExceptionMiddleware.EsRechazoDelUsuarioGdebaDelPerfil(context, ex))
        {
            // GDEBA rechazo al usuario GDEBA que la persona cargo en su perfil. No es una falla de GDEBA ni del proxy: se resuelve en
            // Mi perfil, igual que la falta de usuario GDEBA, y por eso responde con la misma forma que esa compuerta. Si el usuario
            // rechazado no es el del perfil (el generico de un proceso), sigue como cualquier error de GDEBA.
            _logger.LogWarning("GDEBA rechazo al usuario GDEBA del perfil ({UsuarioGdeba}) en la operacion {Operacion}.", ex.UsuarioConsultaRechazado, ex.Operation);

            context.Response.StatusCode = StatusCodes.Status409Conflict;
            await context.Response.WriteAsJsonAsync(
                new
                {
                    codigo = GdebaExceptionMiddleware.CodigoUsuarioGdebaRechazado,
                    mensaje = $"GDEBA rechazó la consulta con el usuario GDEBA cargado en tu perfil ({ex.UsuarioConsultaRechazado}). Revisá que esté bien escrito en Mi perfil; si es correcto, puede que ese usuario no tenga acceso a este documento."
                },
                cancellationToken: context.RequestAborted);
        }
        catch (GdebaOperationException ex)
        {
            _logger.LogError(
                ex,
                "Fallo la operacion SOAP GDEBA {Operacion}.",
                ex.Operation);

            var problem = new ProblemDetails
            {
                Status = StatusCodes.Status502BadGateway,
                Title = "Error al consultar GDEBA",
                Detail = ex.Message,
                Instance = context.Request.Path
            };
            problem.Extensions["operacion"] = ex.Operation;

            if (ex.StatusCode is not null)
            {
                problem.Extensions["estadoHttpGdeba"] = ex.StatusCode.Value;
            }

            if (!string.IsNullOrWhiteSpace(ex.SoapFaultCode))
            {
                problem.Extensions["codigoSoap"] = ex.SoapFaultCode;
            }

            context.Response.StatusCode = StatusCodes.Status502BadGateway;
            await context.Response.WriteAsJsonAsync(
                problem,
                cancellationToken: context.RequestAborted);
        }
        catch (GdebaConfigurationException ex)
        {
            _logger.LogError(ex, "La configuracion GDEBA requerida para procesar la solicitud esta incompleta.");

            var problem = new ProblemDetails
            {
                Status = StatusCodes.Status503ServiceUnavailable,
                Title = ex.PublicTitle,
                Detail = ex.PublicMessage,
                Instance = context.Request.Path
            };

            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            await context.Response.WriteAsJsonAsync(
                problem,
                cancellationToken: context.RequestAborted);
        }
        catch (Exception ex) when (!context.RequestAborted.IsCancellationRequested && !context.Response.HasStarted)
        {
            // Cualquier otra falla (base de datos, bug): sin esto llegaba al front como 500 con cuerpo vacio y solo quedaba en el log de IIS.
            // Se registra con la traza y se responde un ProblemDetails que distingue al menos el timeout de SQL Server.
            _logger.LogError(ex, "Error no previsto al atender {Metodo} {Ruta}.", context.Request.Method, context.Request.Path);

            bool esTimeoutSql = ex is SqlException { Number: -2 };
            ProblemDetails problem = new()
            {
                Status = StatusCodes.Status500InternalServerError,
                Title = esTimeoutSql ? "La consulta tardó demasiado" : "Error interno",
                Detail = esTimeoutSql
                    ? "La base de datos no respondió a tiempo. Volvé a intentar; si se repite, avisá al administrador."
                    : "Se produjo un error inesperado al procesar la solicitud. El detalle quedó registrado en el servidor.",
                Instance = context.Request.Path
            };
            problem.Extensions["codigo"] = esTimeoutSql ? "SQL_TIMEOUT" : "ERROR_INTERNO";

            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            await context.Response.WriteAsJsonAsync(problem, cancellationToken: context.RequestAborted);
        }
    }

    private static bool EsRechazoDelUsuarioGdebaDelPerfil(HttpContext context, GdebaOperationException ex)
    {
        if (ex.UsuarioConsultaRechazado is null)
        {
            return false;
        }

        IUsuarioActualAccessor? usuarioActual = context.RequestServices.GetService<IUsuarioActualAccessor>();
        return string.Equals(usuarioActual?.UsuarioGdeba, ex.UsuarioConsultaRechazado, StringComparison.OrdinalIgnoreCase);
    }
}
