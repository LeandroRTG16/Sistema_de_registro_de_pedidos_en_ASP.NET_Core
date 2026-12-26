namespace RestaurantePedidos.Models;

public sealed record RestaurantConfigDto(
    string Name,
    string Tagline,
    string CurrencySymbol,
    string Address,
    string Phone
);

public sealed record DbStatusDto(
    bool Connected,
    string Server,
    string Database,
    string? ServerVersion,
    int CategoriasCount,
    int ProductosCount,
    int PedidosCount,
    string? Error
);

public sealed record CategoriaDto(
    int Id,
    string Nombre,
    string Descripcion,
    string Icono,
    string ColorHex,
    int OrdenVisual,
    bool Activa,
    int CantidadProductos
);

public sealed record CreateCategoriaRequest(
    string Nombre,
    string? Descripcion,
    string? Icono,
    string? ColorHex,
    int? OrdenVisual
);

public sealed record ProductoDto(
    int Id,
    int CategoriaId,
    string CategoriaNombre,
    string CategoriaColorHex,
    string Nombre,
    string Descripcion,
    decimal Precio,
    string Icono,
    bool Disponible,
    bool Destacado,
    int TiempoPrepMin
);

public sealed record SaveProductoRequest(
    int CategoriaId,
    string Nombre,
    string? Descripcion,
    decimal Precio,
    string? Icono,
    bool Disponible,
    bool Destacado,
    int TiempoPrepMin
);

public sealed record ToggleDisponibilidadRequest(bool Disponible);

public sealed record CreatePedidoItemRequest(
    int ProductoId,
    int Cantidad,
    string? NotasItem
);

public sealed record CreatePedidoRequest(
    string ClienteNombre,
    string TipoAtencion,
    string? NumeroMesa,
    string? DireccionEntrega,
    string? Telefono,
    string? Notas,
    string MetodoPago,
    decimal Descuento,
    decimal? MontoRecibido,
    List<CreatePedidoItemRequest> Items
);

public sealed record DetallePedidoDto(
    int Id,
    int ProductoId,
    string NombreProducto,
    decimal PrecioUnitario,
    int Cantidad,
    decimal Subtotal,
    string? NotasItem
);

public sealed record PedidoDto(
    int Id,
    string CodigoPedido,
    string ClienteNombre,
    string TipoAtencion,
    string? NumeroMesa,
    string? DireccionEntrega,
    string? Telefono,
    string? Notas,
    string MetodoPago,
    string Estado,
    decimal Subtotal,
    decimal Descuento,
    decimal Total,
    decimal? MontoRecibido,
    decimal? Vuelto,
    DateTime FechaCreacion,
    DateTime FechaActualizacion,
    List<DetallePedidoDto> Items
);

public sealed record UpdateEstadoRequest(string Estado);

public sealed record TopProductoDto(
    string NombreProducto,
    int UnidadesVendidas,
    decimal TotalVendido
);

public sealed record VentaCategoriaDto(
    string CategoriaNombre,
    string ColorHex,
    int UnidadesVendidas,
    decimal TotalVendido
);

public sealed record EstadisticasDto(
    int PedidosHoy,
    decimal VentasHoy,
    decimal TicketPromedioHoy,
    int PendientesCount,
    int EnPreparacionCount,
    int ListosCount,
    int EntregadosHoy,
    int TotalPedidosHistorico,
    List<TopProductoDto> TopProductos,
    List<VentaCategoriaDto> VentasPorCategoria
);
