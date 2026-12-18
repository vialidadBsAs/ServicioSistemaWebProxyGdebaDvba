using System.Net;
using System.Runtime.ExceptionServices;
using ServicioSistemaWebProxyGdebaDvba.Application.Abstractions.Gdeba;

namespace ServicioSistemaWebProxyGdebaDvba.Infrastructure.Gdeba;

/// <summary>
/// Resultado de un intento de llegar a GDEBA. Es la unica clasificacion de "llego / no llego" para la marca de conexion:
/// no llego cuando IOP no responde, cuando IOP niega el acceso (sin token, HTTP 401/403) o cuando IOP contesta que GDEBA no esta
/// disponible (HTTP 503). Cualquier otra respuesta, aun de error, prueba que se llega. La espera agotada no se clasifica: depende
/// de lo que se pidio y no dice nada de la conexion.
/// </summary>
internal sealed class IntentoGdeba
{
    private readonly Exception? _falla;

    private IntentoGdeba(HttpResponseMessage? respuesta, Exception? falla, OrigenGdebaNoAccesible? motivoNoLlego)
    {
        this.Respuesta = respuesta;
        _falla = falla;
        this.MotivoNoLlego = motivoNoLlego;
    }

    public HttpResponseMessage? Respuesta { get; }

    /// <summary>Paso en el que se corto el acceso; null cuando el pedido llego.</summary>
    public OrigenGdebaNoAccesible? MotivoNoLlego { get; }

    public bool Llego => this.MotivoNoLlego is null;

    /// <summary>Texto breve para el log.</summary>
    public string Descripcion => _falla is not null
        ? GdebaNoAccesibleException.DescribirMotivo(_falla)
        : $"IOP respondio HTTP {(int)this.Respuesta!.StatusCode}";

    public static bool EsFallaDeLlegada(Exception exception)
    {
        return exception is GdebaNoAccesibleException or HttpRequestException;
    }

    public static IntentoGdeba DesdeFalla(Exception falla)
    {
        return new IntentoGdeba(null, falla, GdebaNoAccesibleException.DeterminarOrigen(falla));
    }

    public static IntentoGdeba DesdeRespuesta(HttpResponseMessage respuesta)
    {
        OrigenGdebaNoAccesible? motivo = respuesta.StatusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => OrigenGdebaNoAccesible.CredencialesIop,
            HttpStatusCode.ServiceUnavailable => OrigenGdebaNoAccesible.ServicioGdeba,
            _ => null
        };

        return new IntentoGdeba(respuesta, null, motivo);
    }

    /// <summary>Libera la respuesta de un intento que no llego y que se va a repetir.</summary>
    public void Descartar()
    {
        this.Respuesta?.Dispose();
    }

    /// <summary>
    /// Devuelve a quien hizo el pedido el resultado de un intento que no llego. La falla original sube tal cual; el rechazo de acceso
    /// (401/403) se entrega como respuesta, que el gateway ya informa como "no accesible"; el 503 sube como "no accesible" para que la
    /// pantalla responda con la copia local en lugar de tratarlo como un error devuelto por GDEBA.
    /// </summary>
    public HttpResponseMessage EntregarSinLlegar()
    {
        if (_falla is not null)
        {
            ExceptionDispatchInfo.Capture(_falla).Throw();
        }

        HttpResponseMessage respuesta = this.Respuesta!;
        if (respuesta.StatusCode == HttpStatusCode.ServiceUnavailable)
        {
            respuesta.Dispose();
            throw new GdebaNoAccesibleException("GDEBA no esta disponible: IOP respondio HTTP 503", OrigenGdebaNoAccesible.ServicioGdeba);
        }

        return respuesta;
    }
}
