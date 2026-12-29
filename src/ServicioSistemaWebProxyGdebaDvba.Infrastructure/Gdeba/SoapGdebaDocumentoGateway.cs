using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Xml.Linq;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ServicioSistemaWebProxyGdebaDvba.Application.Abstractions.Gdeba;
using ServicioSistemaWebProxyGdebaDvba.Application.Documentos.Models;
using ServicioSistemaWebProxyGdebaDvba.Application.Transversales.ControlCuotas.Contracts;
using ServicioSistemaWebProxyGdebaDvba.Application.Transversales.ControlCuotas.Models;
using ServicioSistemaWebProxyGdebaDvba.Application.Transversales.Seguridad.Contracts;
using ServicioSistemaWebProxyGdebaDvba.Domain.ValueObjects;

namespace ServicioSistemaWebProxyGdebaDvba.Infrastructure.Gdeba;

public sealed class SoapGdebaDocumentoGateway : IGdebaDocumentoGateway
{
    private const string ServicioConsultaDocumento = "ws_gdeba_consultaDocumento";

    private readonly HttpClient _httpClient;
    private readonly IUsuarioActualAccessor _usuarioActualAccessor;
    private readonly IRegistroInvocacionesGdeba _registroInvocaciones;
    private readonly IOptions<GdebaOptions> _options;
    private readonly ILogger<SoapGdebaDocumentoGateway> _logger;

    public SoapGdebaDocumentoGateway(
        HttpClient httpClient,
        IUsuarioActualAccessor usuarioActualAccessor,
        IRegistroInvocacionesGdeba registroInvocaciones,
        IOptions<GdebaOptions> options,
        ILogger<SoapGdebaDocumentoGateway> logger)
    {
        _httpClient = httpClient;
        _usuarioActualAccessor = usuarioActualAccessor;
        _registroInvocaciones = registroInvocaciones;
        _options = options;
        _logger = logger;
    }

    public async Task<GdebaDocumentoDetalleDto?> BuscarDetallePorNumeroAsync(
        string numeroDocumento,
        ContextoInvocacionGdeba contextoInvocacion,
        CancellationToken cancellationToken)
    {
        var numeroRecibido = string.IsNullOrWhiteSpace(numeroDocumento)
            ? throw new ArgumentException("El numero del documento es requerido.", nameof(numeroDocumento))
            : numeroDocumento.Trim();
        var numeroNormalizado = SoapGdebaDocumentoGateway.NormalizarNumeroDocumentoParaConsulta(numeroRecibido);

        var contractOptions = this.ResolveSoapContractOptions();
        var serviceContractOptions = this.ResolveConsultaDocumentoServiceContractOptions(contractOptions);
        var serviceOptions = this.ResolveConsultaDocumentoServiceOptions();
        var usuarioConsulta = _usuarioActualAccessor.UsuarioGdeba ?? SoapGdebaDocumentoGateway.ResolverUsuarioConsulta(serviceOptions);
        const string operationName = "buscarDetallePorNumero";
        var envelope = SoapGdebaDocumentoGateway.BuildEnvelope(contractOptions, serviceContractOptions, operationName, numeroNormalizado, usuarioConsulta, assignee: true);

        var document = await this.SendSoapAsync(
            serviceOptions,
            SoapGdebaDocumentoGateway.ResolveSoapOperationContractOptions(
                serviceContractOptions, operationName),
            operationName,
            envelope,
            usuarioConsulta,
            contextoInvocacion,
            cancellationToken);
        var response = SoapGdebaDocumentoGateway.FindFirstElement(
                document, "response") ??
            SoapGdebaDocumentoGateway.FindFirstElement(document, "return");
        if (response is null)
        {
            return null;
        }

        var tipoDocumento = SoapGdebaDocumentoGateway.MapearTipoDocumento(response);
        return new GdebaDocumentoDetalleDto(
            SoapGdebaDocumentoGateway.GetValue(response, "numeroDocumento") ?? numeroNormalizado,
            SoapGdebaDocumentoGateway.GetValue(response, "numeroEspecial"),
            tipoDocumento.Codigo,
            tipoDocumento.Nombre,
            tipoDocumento.Descripcion,
            SoapGdebaDocumentoGateway.GetValue(response, "referencia"),
            SoapGdebaDocumentoGateway.ParseDate(SoapGdebaDocumentoGateway.GetValue(response, "fechaCreacion")),
            SoapGdebaDocumentoGateway.JoinValues(response, "listaFirmantes"),
            SoapGdebaDocumentoGateway.GetValue(response, "urlArchivo"),
            SoapGdebaDocumentoGateway.ParseBool(SoapGdebaDocumentoGateway.GetValue(response, "puedeVerDocumento")),
            SoapGdebaDocumentoGateway.MapHistorial(response));
    }

    public async Task<GdebaDocumentoPdfDto?> BuscarPdfPorNumeroAsync(
        string numeroDocumento,
        ContextoInvocacionGdeba contextoInvocacion,
        CancellationToken cancellationToken)
    {
        var numeroRecibido = string.IsNullOrWhiteSpace(numeroDocumento)
            ? throw new ArgumentException("El numero del documento es requerido.", nameof(numeroDocumento))
            : numeroDocumento.Trim();
        var numeroNormalizado = SoapGdebaDocumentoGateway.NormalizarNumeroDocumentoParaConsulta(numeroRecibido);
        var contractOptions = this.ResolveSoapContractOptions();
        var serviceContractOptions = this.ResolveConsultaDocumentoServiceContractOptions(contractOptions);
        var serviceOptions = this.ResolveConsultaDocumentoServiceOptions();
        var usuarioConsulta = _usuarioActualAccessor.UsuarioGdeba ?? SoapGdebaDocumentoGateway.ResolverUsuarioConsulta(serviceOptions);
        const string operationName = "buscarPDFPorNumero";
        var envelope = SoapGdebaDocumentoGateway.BuildEnvelope(contractOptions, serviceContractOptions, operationName, numeroNormalizado, usuarioConsulta, assignee: false);
        var document = await this.SendSoapAsync(
            serviceOptions,
            SoapGdebaDocumentoGateway.ResolveSoapOperationContractOptions(serviceContractOptions, operationName),
            operationName,
            envelope,
            usuarioConsulta,
            contextoInvocacion,
            cancellationToken);
        var contenidoBase64 = SoapGdebaDocumentoGateway.FindFirstElement(document, "response")?.Value?.Trim() ??
            SoapGdebaDocumentoGateway.FindFirstElement(document, "return")?.Value?.Trim();
        if (string.IsNullOrWhiteSpace(contenidoBase64))
        {
            return null;
        }

        try
        {
            return new GdebaDocumentoPdfDto(numeroNormalizado, Convert.FromBase64String(contenidoBase64));
        }
        catch (FormatException ex)
        {
            throw new GdebaOperationException(operationName, "GDEBA devolvio un PDF con contenido Base64 invalido.", innerException: ex);
        }
    }

    public async Task<bool> UsuarioDeConsultaEsAceptadoAsync(string usuarioConsulta, ContextoInvocacionGdeba contextoInvocacion, CancellationToken cancellationToken)
    {
        GdebaSoapContractsOptions contractOptions = this.ResolveSoapContractOptions();
        GdebaSoapServiceContractOptions serviceContractOptions = this.ResolveConsultaDocumentoServiceContractOptions(contractOptions);
        SoapServiceOptions serviceOptions = this.ResolveConsultaDocumentoServiceOptions();
        const string operationName = "buscarDetallePorNumero";

        // GDEBA comprueba el usuario antes que cualquier otro dato del pedido (verificado el 29/12/2026): por eso el pedido va
        // sin numero de documento. Con un usuario que acepta contesta que falta el numero; con uno que no, el rechazo de autenticacion.
        string envelope = SoapGdebaDocumentoGateway.BuildEnvelope(contractOptions, serviceContractOptions, operationName, numeroDocumento: string.Empty, usuarioConsulta, assignee: false);
        try
        {
            await this.SendSoapAsync(
                serviceOptions, SoapGdebaDocumentoGateway.ResolveSoapOperationContractOptions(serviceContractOptions, operationName),
                operationName, envelope, usuarioConsulta, contextoInvocacion, cancellationToken);
            return true;
        }
        catch (GdebaOperationException ex) when (ex.UsuarioConsultaRechazado is not null)
        {
            return false;
        }
        catch (GdebaOperationException ex) when (ex.SoapFaultCode is not null && !GdebaNoAccesibleException.EsNoAccesible(ex))
        {
            // Cualquier otro error contestado por GDEBA (lo esperado: que falta el numero de documento) significa que el usuario paso.
            return true;
        }
    }

    private async Task<XDocument> SendSoapAsync(
        SoapServiceOptions serviceOptions,
        GdebaSoapOperationContractOptions? operationContractOptions,
        string operationName,
        string envelope,
        string usuarioConsulta,
        ContextoInvocacionGdeba contextoInvocacion,
        CancellationToken cancellationToken)
    {
        var endpoint = SoapGdebaDocumentoGateway.ResolveSoapEndpoint(serviceOptions);
        _logger.LogInformation(
            "Invocando operacion SOAP GDEBA {Operacion} en {Endpoint}.",
            operationName,
            endpoint);

        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        request.Options.Set(GdebaConexionHandler.OrigenDelPedido, contextoInvocacion.Origen);
        if (!string.IsNullOrWhiteSpace(operationContractOptions?.SoapAction))
        {
            request.Headers.Add("SOAPAction", operationContractOptions.SoapAction);
        }

        request.Content = new StringContent(envelope, Encoding.UTF8);
        request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/xml;charset='UTF-8'");

        var stopwatch = Stopwatch.StartNew();
        HttpResponseMessage? response = null;
        int? statusCode = null;
        try
        {
            response = await _httpClient.SendAsync(request, cancellationToken);
            statusCode = (int)response.StatusCode;
            using (response)
            {
                var content = await response.Content.ReadAsStringAsync(cancellationToken);
                XDocument? document = null;
                if (!string.IsNullOrWhiteSpace(content))
                {
                    try
                    {
                        document = XDocument.Parse(content, LoadOptions.PreserveWhitespace);
                    }
                    catch (Exception ex) when (ex is System.Xml.XmlException or ArgumentException)
                    {
                        if (response.IsSuccessStatusCode)
                        {
                            throw new GdebaOperationException(
                                operationName,
                                "GDEBA devolvio una respuesta XML invalida.",
                                (int)response.StatusCode,
                                innerException: ex);
                        }
                    }
                }

                if (!response.IsSuccessStatusCode)
                {
                    var fault = document is null ? null : SoapGdebaDocumentoGateway.FindSoapFault(document);
                    if (fault is not null && SoapGdebaDocumentoGateway.EsRechazoDelUsuarioDeConsulta(fault))
                    {
                        throw this.CrearRechazoDelUsuarioDeConsulta(operationName, usuarioConsulta, fault, (int)response.StatusCode);
                    }

                    throw new GdebaOperationException(
                        operationName,
                        fault?.Message ??
                        $"GDEBA devolvio el error HTTP {(int)response.StatusCode}.",
                        (int)response.StatusCode,
                        fault?.Code);
                }

                if (document is null)
                {
                    throw new GdebaOperationException(operationName, "GDEBA devolvio una respuesta vacia.", (int)response.StatusCode);
                }

                this.ThrowIfSoapFault(document, operationName, usuarioConsulta);
                stopwatch.Stop();
                await _registroInvocaciones.AgregarInvocacionAsync(
                    ServicioConsultaDocumento, operationName,
                    contextoInvocacion, servidorRespondio: true,
                    exitosa: true, statusCode, stopwatch.ElapsedMilliseconds,
                    CancellationToken.None);
                return document;
            }
        }
        catch
        {
            stopwatch.Stop();
            // Un 401/403 es el gateway rechazando el acceso: GDEBA no proceso el pedido y no consume cuota.
            await _registroInvocaciones.AgregarInvocacionAsync(
                ServicioConsultaDocumento, operationName, contextoInvocacion,
                servidorRespondio: statusCode is not null and not (401 or 403), exitosa: false,
                statusCode, stopwatch.ElapsedMilliseconds,
                CancellationToken.None);
            throw;
        }
    }

    private GdebaSoapContractsOptions ResolveSoapContractOptions()
    {
        var contractOptions = _options.Value.SoapContracts;
        if (string.IsNullOrWhiteSpace(contractOptions.EnvelopeNamespace))
        {
            throw new InvalidOperationException("No esta configurado el namespace SOAP Envelope.");
        }

        return contractOptions;
    }

    private GdebaSoapServiceContractOptions ResolveConsultaDocumentoServiceContractOptions(
        GdebaSoapContractsOptions contractOptions)
    {
        if (!contractOptions.Services.TryGetValue(
                GdebaSoapServiceNames.ConsultaDocumento,
                out var serviceContractOptions) ||
            string.IsNullOrWhiteSpace(serviceContractOptions.Namespace))
        {
            throw new InvalidOperationException(
                $"No esta configurado el namespace XML del contrato SOAP '{GdebaSoapServiceNames.ConsultaDocumento}'.");
        }

        return serviceContractOptions;
    }

    private SoapServiceOptions ResolveConsultaDocumentoServiceOptions()
    {
        var soapOptions = this.ResolveEnvironmentOptions().Soap;
        if (soapOptions.Services.TryGetValue(
                GdebaSoapServiceNames.ConsultaDocumento,
                out var configuredService))
        {
            SoapGdebaDocumentoGateway.ValidateSoapServiceOptions(configuredService, GdebaSoapServiceNames.ConsultaDocumento);
            return configuredService;
        }

        throw new InvalidOperationException(
            $"No esta configurado el endpoint SOAP del servicio '{GdebaSoapServiceNames.ConsultaDocumento}'.");
    }

    private GdebaEnvironmentOptions ResolveEnvironmentOptions()
    {
        var options = _options.Value;
        var environmentName = string.IsNullOrWhiteSpace(options.CurrentEnvironment)
            ? GdebaEnvironmentNames.Hml
            : options.CurrentEnvironment.Trim();

        return options.Environments.TryGetValue(environmentName, out var environmentOptions)
            ? environmentOptions
            : throw new InvalidOperationException($"No existe configuracion GDEBA para el ambiente '{environmentName}'.");
    }

    private static GdebaSoapOperationContractOptions?
        ResolveSoapOperationContractOptions(
            GdebaSoapServiceContractOptions serviceContractOptions,
            string operationName)
    {
        return serviceContractOptions.Operations.TryGetValue(operationName, out var operationContractOptions)
            ? operationContractOptions
            : null;
    }

    private static string BuildEnvelope(
        GdebaSoapContractsOptions contractOptions,
        GdebaSoapServiceContractOptions serviceContractOptions,
        string operationName,
        string numeroDocumento,
        string usuarioConsulta,
        bool assignee)
    {
        return $$"""
            <Envelope xmlns="{{contractOptions.EnvelopeNamespace}}">
                <Body>
                    <{{operationName}} xmlns="{{serviceContractOptions.Namespace}}">
                        <request xmlns="">
                            <assignee>{{assignee.ToString().ToLowerInvariant()}}</assignee>
                            <numeroDocumento>{{SoapGdebaDocumentoGateway.EscapeXml(numeroDocumento)}}</numeroDocumento>
                            <numeroEspecial></numeroEspecial>
                            <usuarioConsulta>{{SoapGdebaDocumentoGateway.EscapeXml(usuarioConsulta)}}</usuarioConsulta>
                        </request>
                    </{{operationName}}>
                </Body>
            </Envelope>
            """;
    }

    private static string ResolverUsuarioConsulta(SoapServiceOptions serviceOptions)
    {
        return string.IsNullOrWhiteSpace(serviceOptions.UsuarioConsulta)
            ? throw new GdebaOperationException(
                "ConsultaDocumento",
                "El proxy no tiene configurado un usuario GDEBA para la consulta documental.")
            : serviceOptions.UsuarioConsulta.Trim();
    }

    private static string NormalizarNumeroDocumentoParaConsulta(string numeroDocumento)
    {
        var numero = NumeroGdebaCompleto.Create(numeroDocumento);
        return $"{numero.Tipo}-{numero.Anio}-{numero.Numero:D8}-{numero.Sistema}-{numero.Reparticion}";
    }

    private static (string? Codigo, string? Nombre, string? Descripcion) MapearTipoDocumento(XElement response)
    {
        var tipoDocumento = SoapGdebaDocumentoGateway.FindFirstChild(response, "tipoDocumento");
        var codigo = SoapGdebaDocumentoGateway.GetValue(tipoDocumento, "acronimo") ??
            SoapGdebaDocumentoGateway.GetValue(response, "acronimo");
        var nombre = SoapGdebaDocumentoGateway.GetValue(tipoDocumento, "nombre");
        var descripcion = SoapGdebaDocumentoGateway.GetValue(tipoDocumento, "descripcion");
        var textoTipoDocumento = SoapGdebaDocumentoGateway.GetValue(response, "tipoDocumento");

        if (!string.IsNullOrWhiteSpace(textoTipoDocumento) && tipoDocumento?.Elements().Any() != true)
        {
            var separador = textoTipoDocumento.IndexOfAny([' ', '\t', '\r', '\n']);
            if (separador < 0)
            {
                codigo ??= textoTipoDocumento.Trim();
            }
            else
            {
                codigo ??= textoTipoDocumento[..separador].Trim();
                descripcion ??= textoTipoDocumento[separador..].Trim();
            }
        }

        return (codigo, nombre, descripcion);
    }

    private static IReadOnlyCollection<GdebaHistorialDocumentoDto> MapHistorial(XElement response)
    {
        return response
            .Descendants()
            .Where(x => SoapGdebaDocumentoGateway.IsElement(x, "listaHistorial"))
            .Select(x => new GdebaHistorialDocumentoDto(
                SoapGdebaDocumentoGateway.ParseLong(
                    SoapGdebaDocumentoGateway.GetValue(x, "id") ??
                    SoapGdebaDocumentoGateway.GetValue(x, "idHistorial")) ?? 0,
                SoapGdebaDocumentoGateway.GetValue(x, "actividad"),
                SoapGdebaDocumentoGateway.ParseDate(SoapGdebaDocumentoGateway.GetValue(x, "fechaInicio")),
                SoapGdebaDocumentoGateway.ParseDate(SoapGdebaDocumentoGateway.GetValue(x, "fechaFin")),
                SoapGdebaDocumentoGateway.GetValue(x, "usuario"),
                SoapGdebaDocumentoGateway.GetValue(x, "nombreUsuario"),
                SoapGdebaDocumentoGateway.GetValue(x, "workflowOrigen")))
            .Where(x => x.IdGdeba > 0)
            .ToArray();
    }

    private void ThrowIfSoapFault(XDocument document, string operationName, string usuarioConsulta)
    {
        var fault = SoapGdebaDocumentoGateway.FindSoapFault(document);
        if (fault is null)
        {
            return;
        }

        if (SoapGdebaDocumentoGateway.EsRechazoDelUsuarioDeConsulta(fault))
        {
            throw this.CrearRechazoDelUsuarioDeConsulta(operationName, usuarioConsulta, fault, statusCode: null);
        }

        throw new GdebaOperationException(operationName, fault.Message, soapFaultCode: fault.Code);
    }

    // GDEBA rechaza al usuario de consulta con un error de autenticacion que su propio servicio no logra leer (sus dos partes usan
    // versiones distintas de la misma libreria) y lo que entrega es ese fallo de lectura, un texto que no menciona al usuario. El
    // unico rastro del motivo real es el nombre del error original dentro de ese texto.
    private static bool EsRechazoDelUsuarioDeConsulta(SoapFault fault)
    {
        return fault.Message.Contains("AuthenticationException", StringComparison.OrdinalIgnoreCase);
    }

    // El texto completo de GDEBA queda en el log; hacia arriba sube el hecho: GDEBA rechazo la consulta por ese usuario.
    private GdebaOperationException CrearRechazoDelUsuarioDeConsulta(string operationName, string usuarioConsulta, SoapFault fault, int? statusCode)
    {
        _logger.LogWarning("GDEBA rechazo al usuario de consulta {UsuarioConsulta} en la operacion {Operacion}. Respuesta de GDEBA: {Fault}", usuarioConsulta, operationName, fault.Message);

        return new GdebaOperationException(
            operationName, $"GDEBA rechazo la consulta hecha con el usuario GDEBA '{usuarioConsulta}' (error de autenticacion).",
            statusCode, fault.Code, usuarioConsultaRechazado: usuarioConsulta);
    }

    private static SoapFault? FindSoapFault(XDocument document)
    {
        var fault = document.Descendants().FirstOrDefault(x => SoapGdebaDocumentoGateway.IsElement(x, "Fault"));
        if (fault is null)
        {
            return null;
        }

        return new SoapFault(
            SoapGdebaDocumentoGateway.GetValue(fault, "faultcode"),
            SoapGdebaDocumentoGateway.GetValue(fault, "faultstring") ??
            fault.Value.Trim());
    }

    private static XElement? FindFirstElement(XDocument document, string localName)
    {
        return document.Descendants().FirstOrDefault(x => SoapGdebaDocumentoGateway.IsElement(x, localName));
    }

    private static XElement? FindFirstChild(XElement? parent, string localName)
    {
        if (parent is null)
        {
            return null;
        }

        return parent.Elements().FirstOrDefault(x => SoapGdebaDocumentoGateway.IsElement(x, localName));
    }

    private static string? GetValue(XElement? parent, string localName)
    {
        if (parent is null)
        {
            return null;
        }

        var value = parent
            .Elements()
            .FirstOrDefault(x => SoapGdebaDocumentoGateway.IsElement(x, localName))
            ?.Value;

        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static string? JoinValues(XElement parent, string localName)
    {
        var values = parent
            .Descendants()
            .Where(x => SoapGdebaDocumentoGateway.IsElement(x, localName))
            .Select(x => x.Value?.Trim())
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return values.Length == 0 ? null : string.Join(";", values);
    }

    private static bool IsElement(XElement element, string localName)
    {
        return string.Equals(element.Name.LocalName, localName, StringComparison.OrdinalIgnoreCase);
    }

    private static DateTimeOffset? ParseDate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var formats = new[]
        {
            "dd/MM/yyyy HH:mm:ss",
            "dd/MM/yyyy H:mm:ss",
            "dd/MM/yyyy",
            "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK",
            "yyyy-MM-dd'T'HH:mm:ss",
            "yyyy-MM-dd HH:mm:ss"
        };

        if (DateTimeOffset.TryParseExact(
                value.Trim(),
                formats,
                CultureInfo.GetCultureInfo("es-AR"),
                DateTimeStyles.AssumeLocal,
                out var exactResult))
        {
            return exactResult;
        }

        return DateTimeOffset.TryParse(
            value.Trim(),
            CultureInfo.GetCultureInfo("es-AR"),
            DateTimeStyles.AssumeLocal,
            out var parsed)
            ? parsed
            : null;
    }

    private static bool? ParseBool(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return bool.TryParse(value.Trim(), out var result) ? result : null;
    }

    private static long? ParseLong(string? value)
    {
        return long.TryParse(value?.Trim(), out var result) ? result : null;
    }

    private static Uri ResolveSoapEndpoint(SoapServiceOptions serviceOptions)
    {
        var wsdl = serviceOptions.Wsdl;
        if (string.IsNullOrWhiteSpace(wsdl))
        {
            throw new InvalidOperationException("No esta configurado el WSDL del servicio SOAP.");
        }

        return new Uri(wsdl.Trim(), UriKind.Absolute);
    }

    private static void ValidateSoapServiceOptions(SoapServiceOptions serviceOptions, string serviceName)
    {
        if (string.IsNullOrWhiteSpace(serviceOptions.Wsdl))
        {
            throw new InvalidOperationException($"No esta configurado el WSDL del servicio SOAP '{serviceName}'.");
        }
    }

    private static string EscapeXml(string value)
    {
        return System.Security.SecurityElement.Escape(value) ?? string.Empty;
    }

    private sealed record SoapFault(string? Code, string Message);
}
