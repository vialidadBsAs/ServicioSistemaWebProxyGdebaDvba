using System.Net;
using System.Net.Http.Headers;

namespace ServicioSistemaWebProxyGdebaDvba.Infrastructure.Gdeba;

/// <summary>
/// Unico punto de autenticacion GDEBA: inyecta el Bearer en cada llamada saliente y, si el servidor rechaza el token, lo renueva y reintenta una sola vez.
/// No decide nada sobre la marca de conexion: eso es del paso de conexion (<see cref="GdebaConexionHandler"/>), que envuelve a este.
/// </summary>
internal sealed class GdebaAuthenticationHandler : DelegatingHandler
{
    private readonly IGdebaJwtTokenProvider _tokenProvider;

    public GdebaAuthenticationHandler(IGdebaJwtTokenProvider tokenProvider)
    {
        _tokenProvider = tokenProvider;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        // El pedido se copia antes del primer envio porque un HttpRequestMessage no puede reenviarse.
        PedidoGdebaRepetible pedido = await PedidoGdebaRepetible.CapturarAsync(request, cancellationToken);

        string token = await _tokenProvider.ObtenerTokenAsync(cancellationToken);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        HttpResponseMessage response = await base.SendAsync(request, cancellationToken);
        if (response.StatusCode != HttpStatusCode.Unauthorized)
        {
            return response;
        }

        response.Dispose();
        _tokenProvider.InvalidarToken();
        string tokenRenovado = await _tokenProvider.ObtenerTokenAsync(cancellationToken);
        using HttpRequestMessage reintento = pedido.CrearRequest();
        reintento.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenRenovado);
        return await base.SendAsync(reintento, cancellationToken);
    }
}
