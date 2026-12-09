namespace ServicioSistemaWebProxyGdebaDvba.Application.Workers.Models;

// Refrescados: expedientes ya detallados que se volvieron a consultar porque GDEBA informo una modificacion posterior al ultimo detalle.
// RefrescosPendientes: los que siguen en esa condicion al terminar la corrida; los toma la siguiente, antes del drenaje.
// Corte: cuando una llamada no llego a GDEBA, la corrida se interrumpe en ese expediente; informa cual fue y por que, junto con lo que
// ya se habia leido (los contadores no incluyen al expediente del corte).
public sealed record DetallarExpedientesPendientesResult(int Procesados, int Detallados, int Errores, int PendientesRestantes, int Refrescados, int RefrescosPendientes, bool Cancelada = false, CorteAccesoGdeba? Corte = null, int ReintentosDeAcceso = 0);

// Expediente en el que se corto una corrida por no llegar a GDEBA y el motivo de esa llamada.
public sealed record CorteAccesoGdeba(string NumeroExpediente, string Motivo);
