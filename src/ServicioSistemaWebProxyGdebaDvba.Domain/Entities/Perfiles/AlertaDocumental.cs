using ServicioSistemaWebProxyGdebaDvba.Domain.Common;

namespace ServicioSistemaWebProxyGdebaDvba.Domain.Entities;

// Alerta personal sobre documentos: "avisame cuando aparezca un documento de este tipo", acotable por trata del expediente y por
// usuario generador. La definicion es del usuario; las coincidencias las produce la deteccion institucional, sin importar quien
// trajo el documento (consulta interactiva, refresco manual o worker).
public sealed partial class AlertaDocumental : DomainEntity
{
    private readonly List<CoincidenciaAlertaDocumental> _coincidencias = new();

    private AlertaDocumental()
    {
    }

    public AlertaDocumental(
        Guid perfilUsuarioId, string tipoDocumentoCodigo, string? tipoEspecificoCodigo, Guid? trataId, string? usuarioGenerador, string? nombre, DateTimeOffset fechaCreacion)
    {
        PerfilUsuarioId = perfilUsuarioId == Guid.Empty
            ? throw new ArgumentException("El perfil es requerido.", nameof(perfilUsuarioId))
            : perfilUsuarioId;
        FechaCreacion = fechaCreacion;
        FechaActivacion = fechaCreacion;
        Activa = true;
        this.ActualizarCriterios(tipoDocumentoCodigo, tipoEspecificoCodigo, trataId, usuarioGenerador, nombre);
    }

    public Guid PerfilUsuarioId { get; private set; }

    public PerfilUsuario PerfilUsuario { get; private set; } = null!;

    // Nombre libre que el usuario le da a la alerta; si no lo carga, la pantalla la describe por sus criterios.
    public string? Nombre { get; private set; }

    // Acronimo GDEBA del tipo documental (RS, ACTA, IF...), tal como figura en el numero de actuacion. Es el unico criterio obligatorio.
    public string TipoDocumentoCodigo { get; private set; } = string.Empty;

    // Tipo especifico del catalogo (ACMED acta de medicion, DICTA dictamen, RESO resolucion...), opcional. Un acronimo agrupa varios tipos
    // distintos; el historial de pases informa el tipo especifico de cada documento, asi que se puede alertar por uno solo de ellos.
    public string? TipoEspecificoCodigo { get; private set; }

    public Guid? TrataId { get; private set; }

    public TrataHabilitadaVialidad? Trata { get; private set; }

    public string? UsuarioGenerador { get; private set; }

    public bool Activa { get; private set; }

    public DateTimeOffset FechaCreacion { get; private set; }

    // Desde cuando avisa: la alerta coincide solo con documentos firmados desde el dia en que se activo por ultima vez (al crearla, el dia
    // de creacion). Enterarse de lo que ocurre, no auditar el pasado: lo firmado mientras estuvo pausada no se avisa al reactivarla.
    public DateTimeOffset FechaActivacion { get; private set; }

    public IReadOnlyCollection<CoincidenciaAlertaDocumental> Coincidencias => _coincidencias;

    private static string? Normalizar(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
