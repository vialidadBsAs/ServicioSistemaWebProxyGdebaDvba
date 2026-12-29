namespace ServicioSistemaWebProxyGdebaDvba.Application.Abstractions.Gdeba;

public sealed class GdebaOperationException : Exception
{
    public GdebaOperationException(
        string operation,
        string message,
        int? statusCode = null,
        string? soapFaultCode = null,
        Exception? innerException = null,
        string? usuarioConsultaRechazado = null)
        : base(message, innerException)
    {
        Operation = operation;
        StatusCode = statusCode;
        SoapFaultCode = soapFaultCode;
        UsuarioConsultaRechazado = usuarioConsultaRechazado;
    }

    public string Operation { get; }

    public int? StatusCode { get; }

    public string? SoapFaultCode { get; }

    /// <summary>
    /// Usuario GDEBA con el que se hizo la consulta, cuando GDEBA la rechazo por ese usuario. Null en cualquier otro error.
    /// </summary>
    public string? UsuarioConsultaRechazado { get; }
}
