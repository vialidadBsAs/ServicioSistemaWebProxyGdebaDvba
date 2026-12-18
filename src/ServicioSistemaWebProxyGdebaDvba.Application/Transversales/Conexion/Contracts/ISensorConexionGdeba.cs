using ServicioSistemaWebProxyGdebaDvba.Application.Abstractions.Gdeba;

namespace ServicioSistemaWebProxyGdebaDvba.Application.Transversales.Conexion.Contracts;

/// <summary>
/// Marca de conexion con GDEBA para los pedidos de pantalla. Estado compartido en el proceso:
/// las consultas leen <see cref="Accesible"/> para decidir GDEBA vs copia local sin esperar.
/// La marca no se enciende por un pedido que falla una vez: la enciende el paso de conexion cuando un mismo pedido no llega
/// en todos sus intentos y en ese lapso nadie llego a GDEBA. La reconexion se detecta con cualquier pedido que llegue y con
/// una sonda unica en segundo plano (single-flight + freno), no con polling.
/// </summary>
public interface ISensorConexionGdeba
{
    /// <summary>GDEBA se considera accesible. Arranca en true (optimista) hasta que se confirme una desconexion.</summary>
    bool Accesible { get; }

    /// <summary>Paso en el que se corto el acceso mientras no es accesible; null cuando lo es.</summary>
    OrigenGdebaNoAccesible? OrigenFalla { get; }

    /// <summary>
    /// Cantidad de pedidos que llegaron a GDEBA desde que arranco el proceso. Un pedido la guarda antes de su primer intento y la
    /// entrega al declarar la desconexion: si cambio, alguien llego en el medio y la conexion esta probada.
    /// </summary>
    long ExitosRegistrados { get; }

    /// <summary>Un pedido llego a GDEBA: apaga la marca y anula la cuenta de los pedidos que estaban fallando.</summary>
    void RegistrarExito();

    /// <summary>
    /// Enciende la marca con su motivo, solo si nadie llego a GDEBA desde <paramref name="exitosAlEmpezar"/>.
    /// Devuelve si la marca quedo encendida.
    /// </summary>
    bool DeclararDesconexion(OrigenGdebaNoAccesible origen, long exitosAlEmpezar);

    /// <summary>
    /// Con la marca encendida, dispara en segundo plano una unica sonda de reconexion para el expediente indicado,
    /// respetando el freno configurado. No bloquea ni espera; a lo sumo corre una sonda a la vez.
    /// </summary>
    void SondearSiCorresponde(string numeroGdebaCompleto);
}
