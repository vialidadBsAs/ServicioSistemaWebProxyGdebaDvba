using System.Net.Http.Headers;

namespace ServicioSistemaWebProxyGdebaDvba.Infrastructure.Gdeba;

/// <summary>
/// Copia de un pedido a GDEBA para poder enviarlo mas de una vez: un HttpRequestMessage no puede reenviarse.
/// No copia el encabezado de autorizacion: el token lo pone el paso de autenticacion en cada envio.
/// </summary>
internal sealed class PedidoGdebaRepetible
{
    private readonly HttpMethod _metodo;
    private readonly Uri? _destino;
    private readonly List<KeyValuePair<string, string[]>> _encabezados;
    private readonly byte[]? _contenido;
    private readonly MediaTypeHeaderValue? _tipoContenido;

    private PedidoGdebaRepetible(HttpMethod metodo, Uri? destino, List<KeyValuePair<string, string[]>> encabezados, byte[]? contenido, MediaTypeHeaderValue? tipoContenido)
    {
        _metodo = metodo;
        _destino = destino;
        _encabezados = encabezados;
        _contenido = contenido;
        _tipoContenido = tipoContenido;
    }

    /// <summary>Debe llamarse antes del primer envio: despues el contenido del pedido original ya no se puede leer con seguridad.</summary>
    public static async Task<PedidoGdebaRepetible> CapturarAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        byte[]? contenido = request.Content is null ? null : await request.Content.ReadAsByteArrayAsync(cancellationToken);
        List<KeyValuePair<string, string[]>> encabezados = [];
        foreach (KeyValuePair<string, IEnumerable<string>> encabezado in request.Headers)
        {
            if (string.Equals(encabezado.Key, "Authorization", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            encabezados.Add(new KeyValuePair<string, string[]>(encabezado.Key, encabezado.Value.ToArray()));
        }

        return new PedidoGdebaRepetible(request.Method, request.RequestUri, encabezados, contenido, request.Content?.Headers.ContentType);
    }

    public HttpRequestMessage CrearRequest()
    {
        HttpRequestMessage request = new(_metodo, _destino);
        foreach (KeyValuePair<string, string[]> encabezado in _encabezados)
        {
            request.Headers.TryAddWithoutValidation(encabezado.Key, encabezado.Value);
        }

        if (_contenido is not null)
        {
            ByteArrayContent contenido = new(_contenido);
            if (_tipoContenido is not null)
            {
                contenido.Headers.ContentType = _tipoContenido;
            }

            request.Content = contenido;
        }

        return request;
    }
}
