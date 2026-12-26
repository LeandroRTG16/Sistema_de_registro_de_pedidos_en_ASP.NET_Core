using System.Text.Json;
using Microsoft.Data.SqlClient;
using RestaurantePedidos.Data;
using RestaurantePedidos.Models;

var builder = WebApplication.CreateBuilder(args);

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
});

builder.Services.AddSingleton<DatabaseService>();

var app = builder.Build();

// Inicializar base de datos SQL Server automáticamente al iniciar
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<DatabaseService>();
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
    try
    {
        await db.EnsureDatabaseInitializedAsync();
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "No se pudo inicializar SQL Server al iniciar. Verifica ConnectionStrings:SqlServer en appsettings.json.");
    }
}

app.UseDefaultFiles();
app.UseStaticFiles();

// Configuración del restaurante
app.MapGet("/api/config", (IConfiguration cfg) =>
{
    var section = cfg.GetSection("Restaurant");
    return Results.Ok(new RestaurantConfigDto(
        section["Name"] ?? "Sabor Urbano",
        section["Tagline"] ?? "Sándwiches, Salchipapas y Bebidas Heladas",
        section["CurrencySymbol"] ?? "S/",
        section["Address"] ?? "",
        section["Phone"] ?? ""
    ));
});

// Estado de conexión SQL Server
app.MapGet("/api/health/db", async (DatabaseService db, CancellationToken ct) =>
{
    var status = await db.TestConnectionAsync(ct);
    return status.Connected ? Results.Ok(status) : Results.Json(status, statusCode: StatusCodes.Status503ServiceUnavailable);
});

// Categorías
app.MapGet("/api/categorias", async (DatabaseService db, CancellationToken ct) =>
{
    return Results.Ok(await db.GetCategoriasAsync(ct));
});

app.MapPost("/api/categorias", async (CreateCategoriaRequest req, DatabaseService db, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(req.Nombre))
        return Results.BadRequest(new { error = "El nombre de la categoría es obligatorio." });

    try
    {
        var created = await db.CreateCategoriaAsync(req, ct);
        return Results.Created($"/api/categorias/{created.Id}", created);
    }
    catch (SqlException ex) when (ex.Number is 2627 or 2601)
    {
        return Results.Conflict(new { error = "Ya existe una categoría con ese nombre." });
    }
});

// Productos
app.MapGet("/api/productos", async (int? categoriaId, string? q, bool? soloDisponibles, DatabaseService db, CancellationToken ct) =>
{
    return Results.Ok(await db.GetProductosAsync(categoriaId, q, soloDisponibles ?? false, ct));
});

app.MapPost("/api/productos", async (SaveProductoRequest req, DatabaseService db, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(req.Nombre))
        return Results.BadRequest(new { error = "El nombre del producto es obligatorio." });
    if (req.Precio < 0)
        return Results.BadRequest(new { error = "El precio no puede ser negativo." });

    try
    {
        var created = await db.CreateProductoAsync(req, ct);
        return Results.Created($"/api/productos/{created.Id}", created);
    }
    catch (SqlException ex) when (ex.Number == 547)
    {
        return Results.BadRequest(new { error = "La categoría seleccionada no existe." });
    }
});

app.MapPut("/api/productos/{id:int}", async (int id, SaveProductoRequest req, DatabaseService db, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(req.Nombre))
        return Results.BadRequest(new { error = "El nombre del producto es obligatorio." });
    if (req.Precio < 0)
        return Results.BadRequest(new { error = "El precio no puede ser negativo." });

    var updated = await db.UpdateProductoAsync(id, req, ct);
    return updated is null ? Results.NotFound(new { error = "Producto no encontrado." }) : Results.Ok(updated);
});

app.MapPatch("/api/productos/{id:int}/disponibilidad", async (int id, ToggleDisponibilidadRequest req, DatabaseService db, CancellationToken ct) =>
{
    var ok = await db.ToggleProductoDisponibilidadAsync(id, req.Disponible, ct);
    return ok ? Results.Ok(new { id, disponible = req.Disponible }) : Results.NotFound(new { error = "Producto no encontrado." });
});

app.MapDelete("/api/productos/{id:int}", async (int id, DatabaseService db, CancellationToken ct) =>
{
    var (deleted, error) = await db.DeleteProductoAsync(id, ct);
    if (!deleted)
        return error == "Producto no encontrado." ? Results.NotFound(new { error }) : Results.Conflict(new { error });
    return Results.NoContent();
});

// Pedidos
app.MapGet("/api/pedidos", async (string? estado, string? tipoAtencion, string? q, DatabaseService db, CancellationToken ct) =>
{
    return Results.Ok(await db.GetPedidosAsync(estado, tipoAtencion, q, ct));
});

app.MapGet("/api/pedidos/{id:int}", async (int id, DatabaseService db, CancellationToken ct) =>
{
    var pedido = await db.GetPedidoByIdAsync(id, ct);
    return pedido is null ? Results.NotFound(new { error = "Pedido no encontrado." }) : Results.Ok(pedido);
});

app.MapPost("/api/pedidos", async (CreatePedidoRequest req, DatabaseService db, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(req.ClienteNombre))
        return Results.BadRequest(new { error = "Ingresa el nombre del cliente." });
    if (!DatabaseService.ValidTiposAtencion.Contains(req.TipoAtencion))
        return Results.BadRequest(new { error = "Tipo de atención inválido." });
    if (!DatabaseService.ValidMetodosPago.Contains(req.MetodoPago))
        return Results.BadRequest(new { error = "Método de pago inválido." });
    if (req.Items is null || req.Items.Count == 0)
        return Results.BadRequest(new { error = "Agrega al menos un producto al pedido." });
    if (req.Items.Any(i => i.Cantidad <= 0))
        return Results.BadRequest(new { error = "La cantidad de cada producto debe ser mayor a 0." });
    if (req.TipoAtencion == "Mesa" && string.IsNullOrWhiteSpace(req.NumeroMesa))
        return Results.BadRequest(new { error = "Indica el número de mesa." });
    if (req.TipoAtencion == "Delivery" && string.IsNullOrWhiteSpace(req.DireccionEntrega))
        return Results.BadRequest(new { error = "Indica la dirección de entrega para delivery." });
    if (req.MetodoPago == "Efectivo" && req.MontoRecibido is null)
        return Results.BadRequest(new { error = "Indica con cuánto efectivo paga el cliente." });
    if (req.MetodoPago == "Efectivo" && req.MontoRecibido < 0)
        return Results.BadRequest(new { error = "El efectivo recibido no puede ser negativo." });

    try
    {
        var created = await db.CreatePedidoAsync(req, ct);
        return Results.Created($"/api/pedidos/{created.Id}", created);
    }
    catch (InvalidOperationException ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
});

app.MapPatch("/api/pedidos/{id:int}/estado", async (int id, UpdateEstadoRequest req, DatabaseService db, CancellationToken ct) =>
{
    if (!DatabaseService.ValidEstados.Contains(req.Estado))
        return Results.BadRequest(new { error = "Estado de pedido inválido." });

    var updated = await db.UpdatePedidoEstadoAsync(id, req.Estado, ct);
    return updated is null ? Results.NotFound(new { error = "Pedido no encontrado." }) : Results.Ok(updated);
});

// Estadísticas y resumen
app.MapGet("/api/estadisticas", async (DatabaseService db, CancellationToken ct) =>
{
    return Results.Ok(await db.GetEstadisticasAsync(ct));
});

// Fallback para SPA
app.MapFallbackToFile("index.html");

app.Run();
