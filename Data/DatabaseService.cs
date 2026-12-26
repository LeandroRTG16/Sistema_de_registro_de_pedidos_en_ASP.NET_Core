using System.Data;
using Microsoft.Data.SqlClient;
using RestaurantePedidos.Models;

namespace RestaurantePedidos.Data;

public sealed class DatabaseService
{
    private readonly string _connectionString;
    private readonly ILogger<DatabaseService> _logger;

    public static readonly string[] ValidTiposAtencion = ["Mesa", "Para llevar", "Delivery"];
    public static readonly string[] ValidMetodosPago = ["Efectivo", "Yape / Plin", "Tarjeta", "Transferencia"];
    public static readonly string[] ValidEstados = ["Pendiente", "En preparación", "Listo", "Entregado", "Cancelado"];

    public DatabaseService(IConfiguration configuration, ILogger<DatabaseService> logger)
    {
        _connectionString = configuration.GetConnectionString("SqlServer")
            ?? throw new InvalidOperationException("No se encontró ConnectionStrings:SqlServer en appsettings.json.");
        _logger = logger;
    }

    private SqlConnection CreateConnection() => new(_connectionString);

    public async Task EnsureDatabaseInitializedAsync(CancellationToken ct = default)
    {
        var builder = new SqlConnectionStringBuilder(_connectionString);
        var dbName = string.IsNullOrWhiteSpace(builder.InitialCatalog) ? "RestaurantePedidosDB" : builder.InitialCatalog;

        // 1. Crear la base de datos si no existe (conectando a master)
        var masterBuilder = new SqlConnectionStringBuilder(_connectionString)
        {
            InitialCatalog = "master",
            ConnectTimeout = 10
        };

        await using (var masterConn = new SqlConnection(masterBuilder.ConnectionString))
        {
            await masterConn.OpenAsync(ct);
            await using var cmd = masterConn.CreateCommand();
            cmd.CommandText = """
                IF DB_ID(@dbName) IS NULL
                BEGIN
                    DECLARE @sql NVARCHAR(MAX) = N'CREATE DATABASE ' + QUOTENAME(@dbName);
                    EXEC sp_executesql @sql;
                END
                """;
            cmd.Parameters.Add(new SqlParameter("@dbName", SqlDbType.NVarChar, 128) { Value = dbName });
            await cmd.ExecuteNonQueryAsync(ct);
        }

        // 2. Crear tablas, índices, vista y datos semilla si no existen
        await using var conn = CreateConnection();
        await conn.OpenAsync(ct);

        string[] schemaBatches =
        [
            """
            IF OBJECT_ID(N'dbo.Categorias', N'U') IS NULL
            BEGIN
                CREATE TABLE dbo.Categorias (
                    Id           INT IDENTITY(1,1) PRIMARY KEY,
                    Nombre       NVARCHAR(80)  NOT NULL UNIQUE,
                    Descripcion  NVARCHAR(220) NOT NULL DEFAULT '',
                    Icono        NVARCHAR(16)  NOT NULL DEFAULT N'🍽️',
                    ColorHex     NVARCHAR(20)  NOT NULL DEFAULT N'#D9532F',
                    OrdenVisual  INT           NOT NULL DEFAULT 1,
                    Activa       BIT           NOT NULL DEFAULT 1
                );
            END
            """,
            """
            IF OBJECT_ID(N'dbo.Productos', N'U') IS NULL
            BEGIN
                CREATE TABLE dbo.Productos (
                    Id             INT IDENTITY(1,1) PRIMARY KEY,
                    CategoriaId    INT           NOT NULL,
                    Nombre         NVARCHAR(120) NOT NULL,
                    Descripcion    NVARCHAR(320) NOT NULL DEFAULT '',
                    Precio         DECIMAL(10,2) NOT NULL CHECK (Precio >= 0),
                    Icono          NVARCHAR(16)  NOT NULL DEFAULT N'🍽️',
                    Disponible     BIT           NOT NULL DEFAULT 1,
                    Destacado      BIT           NOT NULL DEFAULT 0,
                    TiempoPrepMin  INT           NOT NULL DEFAULT 10,
                    FechaCreacion  DATETIME2     NOT NULL DEFAULT SYSUTCDATETIME(),
                    CONSTRAINT FK_Productos_Categorias FOREIGN KEY (CategoriaId)
                        REFERENCES dbo.Categorias(Id)
                );
                CREATE INDEX IX_Productos_CategoriaId ON dbo.Productos(CategoriaId);
            END
            """,
            """
            IF OBJECT_ID(N'dbo.Pedidos', N'U') IS NULL
            BEGIN
                CREATE TABLE dbo.Pedidos (
                    Id                  INT IDENTITY(1,1) PRIMARY KEY,
                    CodigoPedido        NVARCHAR(20)  NOT NULL UNIQUE,
                    ClienteNombre       NVARCHAR(120) NOT NULL,
                    TipoAtencion        NVARCHAR(30)  NOT NULL CHECK (TipoAtencion IN (N'Mesa', N'Para llevar', N'Delivery')),
                    NumeroMesa          NVARCHAR(20)  NULL,
                    DireccionEntrega    NVARCHAR(240) NULL,
                    Telefono            NVARCHAR(30)  NULL,
                    Notas               NVARCHAR(400) NULL,
                    MetodoPago          NVARCHAR(40)  NOT NULL CHECK (MetodoPago IN (N'Efectivo', N'Yape / Plin', N'Tarjeta', N'Transferencia')),
                    Estado              NVARCHAR(30)  NOT NULL DEFAULT N'Pendiente'
                                        CHECK (Estado IN (N'Pendiente', N'En preparación', N'Listo', N'Entregado', N'Cancelado')),
                    Subtotal            DECIMAL(10,2) NOT NULL DEFAULT 0,
                    Descuento           DECIMAL(10,2) NOT NULL DEFAULT 0,
                    Total               DECIMAL(10,2) NOT NULL DEFAULT 0,
                    MontoRecibido       DECIMAL(10,2) NULL,
                    Vuelto              DECIMAL(10,2) NULL,
                    FechaCreacion       DATETIME2     NOT NULL DEFAULT SYSDATETIME(),
                    FechaActualizacion  DATETIME2     NOT NULL DEFAULT SYSDATETIME()
                );
                CREATE INDEX IX_Pedidos_Estado_Fecha ON dbo.Pedidos(Estado, FechaCreacion DESC);
            END
            """,
            """
            IF COL_LENGTH(N'dbo.Pedidos', N'MontoRecibido') IS NULL
                ALTER TABLE dbo.Pedidos ADD MontoRecibido DECIMAL(10,2) NULL;
            IF COL_LENGTH(N'dbo.Pedidos', N'Vuelto') IS NULL
                ALTER TABLE dbo.Pedidos ADD Vuelto DECIMAL(10,2) NULL;
            """,
            """
            IF OBJECT_ID(N'dbo.DetallePedidos', N'U') IS NULL
            BEGIN
                CREATE TABLE dbo.DetallePedidos (
                    Id              INT IDENTITY(1,1) PRIMARY KEY,
                    PedidoId        INT           NOT NULL,
                    ProductoId      INT           NOT NULL,
                    NombreProducto  NVARCHAR(120) NOT NULL,
                    PrecioUnitario  DECIMAL(10,2) NOT NULL CHECK (PrecioUnitario >= 0),
                    Cantidad        INT           NOT NULL CHECK (Cantidad > 0),
                    Subtotal        DECIMAL(10,2) NOT NULL CHECK (Subtotal >= 0),
                    NotasItem       NVARCHAR(240) NULL,
                    CONSTRAINT FK_DetallePedidos_Pedidos FOREIGN KEY (PedidoId)
                        REFERENCES dbo.Pedidos(Id) ON DELETE CASCADE,
                    CONSTRAINT FK_DetallePedidos_Productos FOREIGN KEY (ProductoId)
                        REFERENCES dbo.Productos(Id)
                );
                CREATE INDEX IX_DetallePedidos_PedidoId ON dbo.DetallePedidos(PedidoId);
            END
            """,
            """
            CREATE OR ALTER VIEW dbo.vw_ResumenPedidos
            AS
            SELECT
                p.Id,
                p.CodigoPedido,
                p.ClienteNombre,
                p.TipoAtencion,
                p.NumeroMesa,
                p.MetodoPago,
                p.Estado,
                p.Subtotal,
                p.Descuento,
                p.Total,
                p.MontoRecibido,
                p.Vuelto,
                ISNULL(SUM(d.Cantidad), 0) AS TotalUnidades,
                COUNT(d.Id)                AS TotalLineas,
                p.FechaCreacion,
                p.FechaActualizacion
            FROM dbo.Pedidos p
            LEFT JOIN dbo.DetallePedidos d ON d.PedidoId = p.Id
            GROUP BY
                p.Id, p.CodigoPedido, p.ClienteNombre, p.TipoAtencion, p.NumeroMesa,
                p.MetodoPago, p.Estado, p.Subtotal, p.Descuento, p.Total,
                p.MontoRecibido, p.Vuelto, p.FechaCreacion, p.FechaActualizacion;
            """
        ];

        foreach (var batch in schemaBatches)
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = batch;
            await cmd.ExecuteNonQueryAsync(ct);
        }

        // 3. Seed Categorías
        await using (var seedCatCmd = conn.CreateCommand())
        {
            seedCatCmd.CommandText = """
                IF NOT EXISTS (SELECT 1 FROM dbo.Categorias)
                BEGIN
                    INSERT INTO dbo.Categorias (Nombre, Descripcion, Icono, ColorHex, OrdenVisual, Activa) VALUES
                    (N'Sándwiches',      N'Sándwiches artesanales calientes y fríos recién hechos',         N'🥪', N'#D9532F', 1, 1),
                    (N'Salchipapas',     N'Papas nativas crocantes con salchicha, carnes y salsas caseras', N'🍟', N'#E67E22', 2, 1),
                    (N'Hamburguesas',    N'Hamburguesas a la parrilla en pan brioche suave',                N'🍔', N'#B03A2E', 3, 1),
                    (N'Bebidas Heladas', N'Frappés, milkshakes, limonadas frozen y smoothies bien helados', N'🧊', N'#0284C7', 4, 1),
                    (N'Bebidas Frías',   N'Gaseosas, jugos naturales, chicha morada, té helado y agua',     N'🥤', N'#0D9488', 5, 1),
                    (N'Acompañamientos', N'Alitas, tequeños, nuggets y porciones para compartir',           N'🍗', N'#CA8A04', 6, 1),
                    (N'Postres',         N'Dulces artesanales para cerrar tu pedido con broche de oro',     N'🍰', N'#9333EA', 7, 1);
                END
                """;
            await seedCatCmd.ExecuteNonQueryAsync(ct);
        }

        // 4. Seed Productos
        await using (var seedProdCmd = conn.CreateCommand())
        {
            seedProdCmd.CommandText = """
                IF NOT EXISTS (SELECT 1 FROM dbo.Productos)
                BEGIN
                    DECLARE @CatSand INT = (SELECT Id FROM dbo.Categorias WHERE Nombre = N'Sándwiches');
                    DECLARE @CatSalc INT = (SELECT Id FROM dbo.Categorias WHERE Nombre = N'Salchipapas');
                    DECLARE @CatHamb INT = (SELECT Id FROM dbo.Categorias WHERE Nombre = N'Hamburguesas');
                    DECLARE @CatBHel INT = (SELECT Id FROM dbo.Categorias WHERE Nombre = N'Bebidas Heladas');
                    DECLARE @CatBFri INT = (SELECT Id FROM dbo.Categorias WHERE Nombre = N'Bebidas Frías');
                    DECLARE @CatAcom INT = (SELECT Id FROM dbo.Categorias WHERE Nombre = N'Acompañamientos');
                    DECLARE @CatPost INT = (SELECT Id FROM dbo.Categorias WHERE Nombre = N'Postres');

                    INSERT INTO dbo.Productos (CategoriaId, Nombre, Descripcion, Precio, Icono, Disponible, Destacado, TiempoPrepMin) VALUES
                    (@CatSand, N'Sándwich de Pollo Deshilachado', N'Pan francés crocante, pollo jugoso, apio, lechuga y mayonesa casera.', 14.50, N'🥪', 1, 1, 8),
                    (@CatSand, N'Club Sándwich Triple',           N'Triple pan de molde con pollo, jamón, queso edam, huevo, tocino y papas al hilo.', 22.00, N'🥪', 1, 1, 12),
                    (@CatSand, N'Sándwich Mixto Especial',        N'Jamón inglés, queso fundido, tomate y toque de orégano en pan tostado.', 12.00, N'🧀', 1, 0, 7),
                    (@CatSand, N'Sándwich de Chicharrón Criollo', N'Panceta crocante, camote frito y salsa criolla fresca con hierbabuena.', 18.50, N'🥖', 1, 1, 10),
                    (@CatSand, N'Sándwich Caprese en Ciabatta',   N'Mozzarella fresca, tomate confitado, albahaca y pesto de la casa.', 16.00, N'🌿', 1, 0, 8),

                    (@CatSalc, N'Salchipapa Clásica',             N'Papas crocantes con hot dog frankfurter dorado y todas las cremas.', 15.00, N'🍟', 1, 1, 10),
                    (@CatSalc, N'Salchipapa Especial',            N'Con doble salchicha, huevo frito, queso cheddar derretido y papas al hilo.', 19.50, N'🍳', 1, 1, 12),
                    (@CatSalc, N'Salchipapa a lo Pobre',          N'Papas fritas, salchicha, chorizo, plátano maduro, huevo y ensalada.', 23.00, N'🔥', 1, 0, 14),
                    (@CatSalc, N'Salchipapa Royal con Pollo',     N'Papas nativas, pollo grillado en tiras, tocino crocante y salsa golf.', 24.50, N'👑', 1, 1, 14),
                    (@CatSalc, N'Salchipapa Familiar',            N'Porción grande para compartir (3-4 personas) con salsas variadas.', 36.00, N'🍱', 1, 0, 16),

                    (@CatHamb, N'Hamburguesa Clásica',            N'Carne 100% res a la parrilla, lechuga, tomate, cebolla y papas fritas.', 17.00, N'🍔', 1, 0, 12),
                    (@CatHamb, N'Hamburguesa Royal',              N'Carne artesanal, queso cheddar, huevo frito, tocino ahumado y papas.', 21.50, N'🍔', 1, 1, 14),
                    (@CatHamb, N'Hamburguesa Doble Cheese Bacon', N'Doble carne, doble queso fundido, tocino crocante y salsa BBQ.', 26.00, N'🥓', 1, 1, 15),
                    (@CatHamb, N'Crispy Chicken Burger',          N'Pechuga empanizada extra crocante, coleslaw y salsa tártara.', 20.00, N'🐔', 1, 0, 13),

                    (@CatBHel, N'Limonada Frozen',                N'Limón recién exprimido granizado con hielo frappé bien helado.', 9.50, N'🍋', 1, 1, 5),
                    (@CatBHel, N'Frappé de Café Mocha',           N'Espresso helado licuado con chocolate, leche fría y crema batida.', 13.50, N'🧋', 1, 1, 6),
                    (@CatBHel, N'Milkshake de Oreo',              N'Helado de vainilla, leche helada y galletas Oreo trituradas.', 14.00, N'🥤', 1, 1, 6),
                    (@CatBHel, N'Milkshake de Fresa',             N'Cremoso batido helado de fresas naturales con topping de fresa.', 13.50, N'🍓', 1, 0, 6),
                    (@CatBHel, N'Smoothie de Mango y Maracuyá',   N'Fruta tropical congelada, toque de miel y hielo molido.', 12.00, N'🥭', 1, 0, 5),
                    (@CatBHel, N'Maracuyá Frozen',                N'Pulpa de maracuyá natural bien helada al punto exacto de dulzor.', 10.00, N'🧊', 1, 0, 5),

                    (@CatBFri, N'Chicha Morada (Vaso 500 ml)',    N'Elaborada en casa con maíz morado, piña, manzana, canela y limón.', 7.00, N'🍇', 1, 1, 2),
                    (@CatBFri, N'Chicha Morada (Jarra 1 L)',      N'Ideal para compartir en mesa, bien refrigerada.', 16.00, N'🫗', 1, 0, 3),
                    (@CatBFri, N'Gaseosa Helada 500 ml',          N'Inca Kola, Coca-Cola o Sprite (indicar sabor en notas).', 6.00, N'🥤', 1, 0, 1),
                    (@CatBFri, N'Té Helado de Durazno',           N'Infusión fría refrescante con notas naturales de durazno.', 7.50, N'🍑', 1, 0, 2),
                    (@CatBFri, N'Jugo de Naranja Natural',        N'100% naranja recién exprimida servida fría.', 9.00, N'🍊', 1, 0, 4),
                    (@CatBFri, N'Agua Mineral sin Gas 600 ml',    N'Botella bien fría.', 4.50, N'💧', 1, 0, 1),

                    (@CatAcom, N'Tequeños de Queso (6 und)',      N'Acompañados con salsa guacamole cremosa.', 14.00, N'🥟', 1, 1, 9),
                    (@CatAcom, N'Alitas BBQ (6 und)',             N'Bañadas en salsa barbecue ahumada con papas fritas.', 21.00, N'🍗', 1, 1, 14),
                    (@CatAcom, N'Porción de Papas Fritas',        N'Papas doradas crocantes con sal marina y cremas.', 9.00, N'🍟', 1, 0, 8),
                    (@CatAcom, N'Nuggets de Pollo (8 und)',       N'Crujientes por fuera, tiernos por dentro, con honey mustard.', 15.00, N'🍤', 1, 0, 10),

                    (@CatPost, N'Brownie con Helado',             N'Brownie tibio de chocolate con bola de helado de vainilla.', 13.00, N'🍫', 1, 1, 5),
                    (@CatPost, N'Cheesecake de Fresa',            N'Porción cremosa con base de galleta y coulis de fresa.', 12.50, N'🍰', 1, 0, 3),
                    (@CatPost, N'Churros Rellenos (4 und)',       N'Espolvoreados con azúcar y canela, rellenos de manjar.', 10.50, N'🍩', 1, 0, 6);
                END
                """;
            await seedProdCmd.ExecuteNonQueryAsync(ct);
        }

        _logger.LogInformation("Base de datos SQL Server '{Database}' inicializada correctamente en '{Server}'.", dbName, builder.DataSource);
    }

    public async Task<DbStatusDto> TestConnectionAsync(CancellationToken ct = default)
    {
        var builder = new SqlConnectionStringBuilder(_connectionString);
        try
        {
            await using var conn = CreateConnection();
            await conn.OpenAsync(ct);

            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT
                    CAST(SERVERPROPERTY('ProductVersion') AS NVARCHAR(60)),
                    (SELECT COUNT(*) FROM dbo.Categorias),
                    (SELECT COUNT(*) FROM dbo.Productos),
                    (SELECT COUNT(*) FROM dbo.Pedidos);
                """;

            await using var reader = await cmd.ExecuteReaderAsync(ct);
            await reader.ReadAsync(ct);

            return new DbStatusDto(
                Connected: true,
                Server: builder.DataSource,
                Database: conn.Database,
                ServerVersion: reader.IsDBNull(0) ? null : reader.GetString(0),
                CategoriasCount: reader.GetInt32(1),
                ProductosCount: reader.GetInt32(2),
                PedidosCount: reader.GetInt32(3),
                Error: null
            );
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error al conectar con SQL Server.");
            return new DbStatusDto(
                Connected: false,
                Server: builder.DataSource,
                Database: builder.InitialCatalog,
                ServerVersion: null,
                CategoriasCount: 0,
                ProductosCount: 0,
                PedidosCount: 0,
                Error: ex.Message
            );
        }
    }

    public async Task<List<CategoriaDto>> GetCategoriasAsync(CancellationToken ct = default)
    {
        var list = new List<CategoriaDto>();
        await using var conn = CreateConnection();
        await conn.OpenAsync(ct);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT
                c.Id, c.Nombre, c.Descripcion, c.Icono, c.ColorHex, c.OrdenVisual, c.Activa,
                COUNT(p.Id) AS CantidadProductos
            FROM dbo.Categorias c
            LEFT JOIN dbo.Productos p ON p.CategoriaId = c.Id
            WHERE c.Activa = 1
            GROUP BY c.Id, c.Nombre, c.Descripcion, c.Icono, c.ColorHex, c.OrdenVisual, c.Activa
            ORDER BY c.OrdenVisual ASC, c.Nombre ASC;
            """;

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            list.Add(new CategoriaDto(
                reader.GetInt32(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetInt32(5),
                reader.GetBoolean(6),
                reader.GetInt32(7)
            ));
        }
        return list;
    }

    public async Task<CategoriaDto> CreateCategoriaAsync(CreateCategoriaRequest req, CancellationToken ct = default)
    {
        var nombre = req.Nombre.Trim();
        var desc = (req.Descripcion ?? string.Empty).Trim();
        var icono = string.IsNullOrWhiteSpace(req.Icono) ? "🍽️" : req.Icono.Trim();
        var color = string.IsNullOrWhiteSpace(req.ColorHex) ? "#D9532F" : req.ColorHex.Trim();

        await using var conn = CreateConnection();
        await conn.OpenAsync(ct);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            DECLARE @orden INT = ISNULL(@ordenInput, (SELECT ISNULL(MAX(OrdenVisual), 0) + 1 FROM dbo.Categorias));
            INSERT INTO dbo.Categorias (Nombre, Descripcion, Icono, ColorHex, OrdenVisual, Activa)
            OUTPUT INSERTED.Id, INSERTED.Nombre, INSERTED.Descripcion, INSERTED.Icono, INSERTED.ColorHex, INSERTED.OrdenVisual, INSERTED.Activa
            VALUES (@nombre, @desc, @icono, @color, @orden, 1);
            """;
        cmd.Parameters.AddWithValue("@nombre", nombre);
        cmd.Parameters.AddWithValue("@desc", desc);
        cmd.Parameters.AddWithValue("@icono", icono);
        cmd.Parameters.AddWithValue("@color", color);
        cmd.Parameters.AddWithValue("@ordenInput", (object?)req.OrdenVisual ?? DBNull.Value);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);
        return new CategoriaDto(
            reader.GetInt32(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetString(4),
            reader.GetInt32(5),
            reader.GetBoolean(6),
            0
        );
    }

    public async Task<List<ProductoDto>> GetProductosAsync(int? categoriaId, string? search, bool soloDisponibles, CancellationToken ct = default)
    {
        var list = new List<ProductoDto>();
        await using var conn = CreateConnection();
        await conn.OpenAsync(ct);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT
                p.Id, p.CategoriaId, c.Nombre, c.ColorHex, p.Nombre, p.Descripcion,
                p.Precio, p.Icono, p.Disponible, p.Destacado, p.TiempoPrepMin
            FROM dbo.Productos p
            INNER JOIN dbo.Categorias c ON c.Id = p.CategoriaId
            WHERE c.Activa = 1
              AND (@catId IS NULL OR p.CategoriaId = @catId)
              AND (@soloDisp = 0 OR p.Disponible = 1)
              AND (@q IS NULL OR p.Nombre LIKE N'%' + @q + N'%' OR p.Descripcion LIKE N'%' + @q + N'%' OR c.Nombre LIKE N'%' + @q + N'%')
            ORDER BY c.OrdenVisual ASC, p.Destacado DESC, p.Nombre ASC;
            """;
        cmd.Parameters.Add(new SqlParameter("@catId", SqlDbType.Int) { Value = (object?)categoriaId ?? DBNull.Value });
        cmd.Parameters.Add(new SqlParameter("@soloDisp", SqlDbType.Bit) { Value = soloDisponibles });
        cmd.Parameters.Add(new SqlParameter("@q", SqlDbType.NVarChar, 120)
        {
            Value = string.IsNullOrWhiteSpace(search) ? DBNull.Value : search.Trim()
        });

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            list.Add(new ProductoDto(
                reader.GetInt32(0),
                reader.GetInt32(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5),
                reader.GetDecimal(6),
                reader.GetString(7),
                reader.GetBoolean(8),
                reader.GetBoolean(9),
                reader.GetInt32(10)
            ));
        }
        return list;
    }

    public async Task<ProductoDto> CreateProductoAsync(SaveProductoRequest req, CancellationToken ct = default)
    {
        await using var conn = CreateConnection();
        await conn.OpenAsync(ct);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO dbo.Productos (CategoriaId, Nombre, Descripcion, Precio, Icono, Disponible, Destacado, TiempoPrepMin)
            VALUES (@catId, @nombre, @desc, @precio, @icono, @disponible, @destacado, @tiempo);
            DECLARE @newId INT = SCOPE_IDENTITY();
            SELECT
                p.Id, p.CategoriaId, c.Nombre, c.ColorHex, p.Nombre, p.Descripcion,
                p.Precio, p.Icono, p.Disponible, p.Destacado, p.TiempoPrepMin
            FROM dbo.Productos p
            INNER JOIN dbo.Categorias c ON c.Id = p.CategoriaId
            WHERE p.Id = @newId;
            """;
        AddProductoParameters(cmd, req);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);
        return ReadProducto(reader);
    }

    public async Task<ProductoDto?> UpdateProductoAsync(int id, SaveProductoRequest req, CancellationToken ct = default)
    {
        await using var conn = CreateConnection();
        await conn.OpenAsync(ct);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE dbo.Productos
            SET CategoriaId = @catId,
                Nombre = @nombre,
                Descripcion = @desc,
                Precio = @precio,
                Icono = @icono,
                Disponible = @disponible,
                Destacado = @destacado,
                TiempoPrepMin = @tiempo
            WHERE Id = @id;

            IF @@ROWCOUNT > 0
            SELECT
                p.Id, p.CategoriaId, c.Nombre, c.ColorHex, p.Nombre, p.Descripcion,
                p.Precio, p.Icono, p.Disponible, p.Destacado, p.TiempoPrepMin
            FROM dbo.Productos p
            INNER JOIN dbo.Categorias c ON c.Id = p.CategoriaId
            WHERE p.Id = @id;
            """;
        cmd.Parameters.AddWithValue("@id", id);
        AddProductoParameters(cmd, req);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        return ReadProducto(reader);
    }

    public async Task<bool> ToggleProductoDisponibilidadAsync(int id, bool disponible, CancellationToken ct = default)
    {
        await using var conn = CreateConnection();
        await conn.OpenAsync(ct);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE dbo.Productos SET Disponible = @disp WHERE Id = @id;";
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@disp", disponible);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    public async Task<(bool Deleted, string? Error)> DeleteProductoAsync(int id, CancellationToken ct = default)
    {
        await using var conn = CreateConnection();
        await conn.OpenAsync(ct);

        await using var checkCmd = conn.CreateCommand();
        checkCmd.CommandText = "SELECT COUNT(1) FROM dbo.DetallePedidos WHERE ProductoId = @id;";
        checkCmd.Parameters.AddWithValue("@id", id);
        var refs = (int)(await checkCmd.ExecuteScalarAsync(ct) ?? 0);
        if (refs > 0)
        {
            return (false, "No se puede eliminar porque ya forma parte de pedidos registrados. Desactívalo como 'Agotado' para conservar el historial.");
        }

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM dbo.Productos WHERE Id = @id;";
        cmd.Parameters.AddWithValue("@id", id);
        var rows = await cmd.ExecuteNonQueryAsync(ct);
        return (rows > 0, rows > 0 ? null : "Producto no encontrado.");
    }

    public async Task<PedidoDto> CreatePedidoAsync(CreatePedidoRequest req, CancellationToken ct = default)
    {
        await using var conn = CreateConnection();
        await conn.OpenAsync(ct);
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);

        try
        {
            // Consultar precios oficiales desde SQL Server
            var resolvedItems = new List<(int ProductoId, string Nombre, decimal Precio, int Cantidad, string? NotasItem, decimal Subtotal)>();

            foreach (var item in req.Items)
            {
                await using var prodCmd = conn.CreateCommand();
                prodCmd.Transaction = tx;
                prodCmd.CommandText = "SELECT Nombre, Precio, Disponible FROM dbo.Productos WHERE Id = @id;";
                prodCmd.Parameters.AddWithValue("@id", item.ProductoId);

                await using var r = await prodCmd.ExecuteReaderAsync(ct);
                if (!await r.ReadAsync(ct))
                {
                    throw new InvalidOperationException($"El producto con ID {item.ProductoId} no existe.");
                }
                var prodNombre = r.GetString(0);
                var prodPrecio = r.GetDecimal(1);
                var prodDisponible = r.GetBoolean(2);
                if (!prodDisponible)
                {
                    throw new InvalidOperationException($"El producto '{prodNombre}' se encuentra agotado.");
                }

                var subLine = Math.Round(prodPrecio * item.Cantidad, 2);
                var notaLimpia = string.IsNullOrWhiteSpace(item.NotasItem) ? null : item.NotasItem.Trim();
                resolvedItems.Add((item.ProductoId, prodNombre, prodPrecio, item.Cantidad, notaLimpia, subLine));
            }

            var subtotal = resolvedItems.Sum(i => i.Subtotal);
            var descuento = Math.Clamp(Math.Round(req.Descuento, 2), 0m, subtotal);
            var total = Math.Max(0m, subtotal - descuento);

            decimal? montoRecibido = null;
            decimal? vuelto = null;
            if (req.MetodoPago == "Efectivo")
            {
                if (req.MontoRecibido is null)
                {
                    throw new InvalidOperationException("Indica con cuánto efectivo paga el cliente.");
                }
                montoRecibido = Math.Round(req.MontoRecibido.Value, 2);
                if (montoRecibido < total)
                {
                    throw new InvalidOperationException($"El efectivo recibido ({montoRecibido:0.00}) es menor al total ({total:0.00}).");
                }
                vuelto = Math.Round(montoRecibido.Value - total, 2);
            }

            // Insertar cabecera con código temporal único, luego actualizar a PED-0001
            var tempCode = $"TMP-{Guid.NewGuid():N}"[..20];
            int pedidoId;
            await using (var insCmd = conn.CreateCommand())
            {
                insCmd.Transaction = tx;
                insCmd.CommandText = """
                    INSERT INTO dbo.Pedidos (
                        CodigoPedido, ClienteNombre, TipoAtencion, NumeroMesa, DireccionEntrega,
                        Telefono, Notas, MetodoPago, Estado, Subtotal, Descuento, Total,
                        MontoRecibido, Vuelto, FechaCreacion, FechaActualizacion
                    )
                    OUTPUT INSERTED.Id
                    VALUES (
                        @codigo, @cliente, @tipo, @mesa, @direccion,
                        @telefono, @notas, @metodo, N'Pendiente', @subtotal, @descuento, @total,
                        @montoRecibido, @vuelto, SYSDATETIME(), SYSDATETIME()
                    );
                    """;
                insCmd.Parameters.AddWithValue("@codigo", tempCode);
                insCmd.Parameters.AddWithValue("@cliente", req.ClienteNombre.Trim());
                insCmd.Parameters.AddWithValue("@tipo", req.TipoAtencion);
                insCmd.Parameters.AddWithValue("@mesa", DbNullIfEmpty(req.NumeroMesa));
                insCmd.Parameters.AddWithValue("@direccion", DbNullIfEmpty(req.DireccionEntrega));
                insCmd.Parameters.AddWithValue("@telefono", DbNullIfEmpty(req.Telefono));
                insCmd.Parameters.AddWithValue("@notas", DbNullIfEmpty(req.Notas));
                insCmd.Parameters.AddWithValue("@metodo", req.MetodoPago);
                insCmd.Parameters.AddWithValue("@subtotal", subtotal);
                insCmd.Parameters.AddWithValue("@descuento", descuento);
                insCmd.Parameters.AddWithValue("@total", total);
                insCmd.Parameters.Add(new SqlParameter("@montoRecibido", SqlDbType.Decimal) { Precision = 10, Scale = 2, Value = (object?)montoRecibido ?? DBNull.Value });
                insCmd.Parameters.Add(new SqlParameter("@vuelto", SqlDbType.Decimal) { Precision = 10, Scale = 2, Value = (object?)vuelto ?? DBNull.Value });
                pedidoId = (int)(await insCmd.ExecuteScalarAsync(ct))!;
            }

            var codigoPedido = $"PED-{pedidoId:D4}";
            await using (var updCodeCmd = conn.CreateCommand())
            {
                updCodeCmd.Transaction = tx;
                updCodeCmd.CommandText = "UPDATE dbo.Pedidos SET CodigoPedido = @code WHERE Id = @id;";
                updCodeCmd.Parameters.AddWithValue("@code", codigoPedido);
                updCodeCmd.Parameters.AddWithValue("@id", pedidoId);
                await updCodeCmd.ExecuteNonQueryAsync(ct);
            }

            foreach (var item in resolvedItems)
            {
                await using var detCmd = conn.CreateCommand();
                detCmd.Transaction = tx;
                detCmd.CommandText = """
                    INSERT INTO dbo.DetallePedidos (PedidoId, ProductoId, NombreProducto, PrecioUnitario, Cantidad, Subtotal, NotasItem)
                    VALUES (@pedidoId, @productoId, @nombre, @precio, @cantidad, @subtotal, @notasItem);
                    """;
                detCmd.Parameters.AddWithValue("@pedidoId", pedidoId);
                detCmd.Parameters.AddWithValue("@productoId", item.ProductoId);
                detCmd.Parameters.AddWithValue("@nombre", item.Nombre);
                detCmd.Parameters.AddWithValue("@precio", item.Precio);
                detCmd.Parameters.AddWithValue("@cantidad", item.Cantidad);
                detCmd.Parameters.AddWithValue("@subtotal", item.Subtotal);
                detCmd.Parameters.AddWithValue("@notasItem", (object?)item.NotasItem ?? DBNull.Value);
                await detCmd.ExecuteNonQueryAsync(ct);
            }

            await tx.CommitAsync(ct);
            return (await GetPedidoByIdAsync(pedidoId, ct))!;
        }
        catch
        {
            await tx.RollbackAsync(ct);
            throw;
        }
    }

    public async Task<List<PedidoDto>> GetPedidosAsync(string? estado, string? tipoAtencion, string? search, CancellationToken ct = default)
    {
        var headers = new Dictionary<int, PedidoDto>();
        var orderIds = new List<int>();

        await using var conn = CreateConnection();
        await conn.OpenAsync(ct);

        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT TOP (150)
                    Id, CodigoPedido, ClienteNombre, TipoAtencion, NumeroMesa, DireccionEntrega,
                    Telefono, Notas, MetodoPago, Estado, Subtotal, Descuento, Total,
                    MontoRecibido, Vuelto, FechaCreacion, FechaActualizacion
                FROM dbo.Pedidos
                WHERE (@estado IS NULL OR Estado = @estado)
                  AND (@tipo IS NULL OR TipoAtencion = @tipo)
                  AND (@q IS NULL
                       OR CodigoPedido LIKE N'%' + @q + N'%'
                       OR ClienteNombre LIKE N'%' + @q + N'%'
                       OR ISNULL(NumeroMesa, N'') LIKE N'%' + @q + N'%'
                       OR ISNULL(Telefono, N'') LIKE N'%' + @q + N'%')
                ORDER BY FechaCreacion DESC;
                """;
            cmd.Parameters.Add(new SqlParameter("@estado", SqlDbType.NVarChar, 30) { Value = DbNullIfEmpty(estado) });
            cmd.Parameters.Add(new SqlParameter("@tipo", SqlDbType.NVarChar, 30) { Value = DbNullIfEmpty(tipoAtencion) });
            cmd.Parameters.Add(new SqlParameter("@q", SqlDbType.NVarChar, 120) { Value = DbNullIfEmpty(search) });

            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var p = ReadPedidoHeader(reader);
                headers[p.Id] = p;
                orderIds.Add(p.Id);
            }
        }

        if (orderIds.Count == 0) return [];

        await using (var detCmd = conn.CreateCommand())
        {
            var paramNames = new List<string>(orderIds.Count);
            for (var i = 0; i < orderIds.Count; i++)
            {
                var pn = $"@p{i}";
                paramNames.Add(pn);
                detCmd.Parameters.AddWithValue(pn, orderIds[i]);
            }

            detCmd.CommandText = $"""
                SELECT Id, PedidoId, ProductoId, NombreProducto, PrecioUnitario, Cantidad, Subtotal, NotasItem
                FROM dbo.DetallePedidos
                WHERE PedidoId IN ({string.Join(",", paramNames)})
                ORDER BY Id ASC;
                """;

            await using var reader = await detCmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var pedidoId = reader.GetInt32(1);
                headers[pedidoId].Items.Add(new DetallePedidoDto(
                    reader.GetInt32(0),
                    reader.GetInt32(2),
                    reader.GetString(3),
                    reader.GetDecimal(4),
                    reader.GetInt32(5),
                    reader.GetDecimal(6),
                    reader.IsDBNull(7) ? null : reader.GetString(7)
                ));
            }
        }

        return orderIds.Select(id => headers[id]).ToList();
    }

    public async Task<PedidoDto?> GetPedidoByIdAsync(int id, CancellationToken ct = default)
    {
        await using var conn = CreateConnection();
        await conn.OpenAsync(ct);

        PedidoDto? header = null;
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT
                    Id, CodigoPedido, ClienteNombre, TipoAtencion, NumeroMesa, DireccionEntrega,
                    Telefono, Notas, MetodoPago, Estado, Subtotal, Descuento, Total,
                    MontoRecibido, Vuelto, FechaCreacion, FechaActualizacion
                FROM dbo.Pedidos
                WHERE Id = @id;
                """;
            cmd.Parameters.AddWithValue("@id", id);

            await using var reader = await cmd.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct)) return null;
            header = ReadPedidoHeader(reader);
        }

        await using (var detCmd = conn.CreateCommand())
        {
            detCmd.CommandText = """
                SELECT Id, ProductoId, NombreProducto, PrecioUnitario, Cantidad, Subtotal, NotasItem
                FROM dbo.DetallePedidos
                WHERE PedidoId = @id
                ORDER BY Id ASC;
                """;
            detCmd.Parameters.AddWithValue("@id", id);

            await using var reader = await detCmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                header.Items.Add(new DetallePedidoDto(
                    reader.GetInt32(0),
                    reader.GetInt32(1),
                    reader.GetString(2),
                    reader.GetDecimal(3),
                    reader.GetInt32(4),
                    reader.GetDecimal(5),
                    reader.IsDBNull(6) ? null : reader.GetString(6)
                ));
            }
        }

        return header;
    }

    public async Task<PedidoDto?> UpdatePedidoEstadoAsync(int id, string estado, CancellationToken ct = default)
    {
        await using var conn = CreateConnection();
        await conn.OpenAsync(ct);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE dbo.Pedidos
            SET Estado = @estado, FechaActualizacion = SYSDATETIME()
            WHERE Id = @id;
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@estado", estado);
        var updated = await cmd.ExecuteNonQueryAsync(ct);
        if (updated == 0) return null;

        return await GetPedidoByIdAsync(id, ct);
    }

    public async Task<EstadisticasDto> GetEstadisticasAsync(CancellationToken ct = default)
    {
        await using var conn = CreateConnection();
        await conn.OpenAsync(ct);

        int pedidosHoy = 0, pendientes = 0, enPrep = 0, listos = 0, entregadosHoy = 0, totalHistorico = 0;
        decimal ventasHoy = 0m, ticketPromedioHoy = 0m;

        await using (var kpiCmd = conn.CreateCommand())
        {
            kpiCmd.CommandText = """
                SELECT
                    SUM(CASE WHEN CAST(FechaCreacion AS DATE) = CAST(SYSDATETIME() AS DATE) AND Estado <> N'Cancelado' THEN 1 ELSE 0 END),
                    ISNULL(SUM(CASE WHEN CAST(FechaCreacion AS DATE) = CAST(SYSDATETIME() AS DATE) AND Estado <> N'Cancelado' THEN Total ELSE 0 END), 0),
                    ISNULL(AVG(CASE WHEN CAST(FechaCreacion AS DATE) = CAST(SYSDATETIME() AS DATE) AND Estado <> N'Cancelado' THEN Total END), 0),
                    SUM(CASE WHEN Estado = N'Pendiente' THEN 1 ELSE 0 END),
                    SUM(CASE WHEN Estado = N'En preparación' THEN 1 ELSE 0 END),
                    SUM(CASE WHEN Estado = N'Listo' THEN 1 ELSE 0 END),
                    SUM(CASE WHEN CAST(FechaCreacion AS DATE) = CAST(SYSDATETIME() AS DATE) AND Estado = N'Entregado' THEN 1 ELSE 0 END),
                    COUNT(*)
                FROM dbo.Pedidos;
                """;
            await using var r = await kpiCmd.ExecuteReaderAsync(ct);
            if (await r.ReadAsync(ct))
            {
                pedidosHoy = r.IsDBNull(0) ? 0 : r.GetInt32(0);
                ventasHoy = r.IsDBNull(1) ? 0m : r.GetDecimal(1);
                ticketPromedioHoy = r.IsDBNull(2) ? 0m : Math.Round(r.GetDecimal(2), 2);
                pendientes = r.IsDBNull(3) ? 0 : r.GetInt32(3);
                enPrep = r.IsDBNull(4) ? 0 : r.GetInt32(4);
                listos = r.IsDBNull(5) ? 0 : r.GetInt32(5);
                entregadosHoy = r.IsDBNull(6) ? 0 : r.GetInt32(6);
                totalHistorico = r.IsDBNull(7) ? 0 : r.GetInt32(7);
            }
        }

        var topProductos = new List<TopProductoDto>();
        await using (var topCmd = conn.CreateCommand())
        {
            topCmd.CommandText = """
                SELECT TOP (6)
                    d.NombreProducto,
                    SUM(d.Cantidad) AS Unidades,
                    SUM(d.Subtotal) AS Total
                FROM dbo.DetallePedidos d
                INNER JOIN dbo.Pedidos p ON p.Id = d.PedidoId
                WHERE p.Estado <> N'Cancelado'
                GROUP BY d.NombreProducto
                ORDER BY Unidades DESC, Total DESC;
                """;
            await using var r = await topCmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                topProductos.Add(new TopProductoDto(r.GetString(0), r.GetInt32(1), r.GetDecimal(2)));
            }
        }

        var ventasPorCategoria = new List<VentaCategoriaDto>();
        await using (var catCmd = conn.CreateCommand())
        {
            catCmd.CommandText = """
                SELECT
                    c.Nombre,
                    c.ColorHex,
                    ISNULL(SUM(v.Cantidad), 0) AS Unidades,
                    ISNULL(SUM(v.Subtotal), 0) AS Total
                FROM dbo.Categorias c
                LEFT JOIN (
                    SELECT pr.CategoriaId, d.Cantidad, d.Subtotal
                    FROM dbo.DetallePedidos d
                    INNER JOIN dbo.Pedidos p ON p.Id = d.PedidoId AND p.Estado <> N'Cancelado'
                    INNER JOIN dbo.Productos pr ON pr.Id = d.ProductoId
                ) v ON v.CategoriaId = c.Id
                WHERE c.Activa = 1
                GROUP BY c.Nombre, c.ColorHex, c.OrdenVisual
                ORDER BY Total DESC, c.OrdenVisual ASC;
                """;
            await using var r = await catCmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                ventasPorCategoria.Add(new VentaCategoriaDto(r.GetString(0), r.GetString(1), r.GetInt32(2), r.GetDecimal(3)));
            }
        }

        return new EstadisticasDto(
            pedidosHoy,
            ventasHoy,
            ticketPromedioHoy,
            pendientes,
            enPrep,
            listos,
            entregadosHoy,
            totalHistorico,
            topProductos,
            ventasPorCategoria
        );
    }

    private static void AddProductoParameters(SqlCommand cmd, SaveProductoRequest req)
    {
        cmd.Parameters.AddWithValue("@catId", req.CategoriaId);
        cmd.Parameters.AddWithValue("@nombre", req.Nombre.Trim());
        cmd.Parameters.AddWithValue("@desc", (req.Descripcion ?? string.Empty).Trim());
        cmd.Parameters.AddWithValue("@precio", Math.Round(req.Precio, 2));
        cmd.Parameters.AddWithValue("@icono", string.IsNullOrWhiteSpace(req.Icono) ? "🍽️" : req.Icono.Trim());
        cmd.Parameters.AddWithValue("@disponible", req.Disponible);
        cmd.Parameters.AddWithValue("@destacado", req.Destacado);
        cmd.Parameters.AddWithValue("@tiempo", Math.Clamp(req.TiempoPrepMin, 1, 180));
    }

    private static ProductoDto ReadProducto(SqlDataReader r) => new(
        r.GetInt32(0),
        r.GetInt32(1),
        r.GetString(2),
        r.GetString(3),
        r.GetString(4),
        r.GetString(5),
        r.GetDecimal(6),
        r.GetString(7),
        r.GetBoolean(8),
        r.GetBoolean(9),
        r.GetInt32(10)
    );

    private static PedidoDto ReadPedidoHeader(SqlDataReader r) => new(
        r.GetInt32(0),
        r.GetString(1),
        r.GetString(2),
        r.GetString(3),
        r.IsDBNull(4) ? null : r.GetString(4),
        r.IsDBNull(5) ? null : r.GetString(5),
        r.IsDBNull(6) ? null : r.GetString(6),
        r.IsDBNull(7) ? null : r.GetString(7),
        r.GetString(8),
        r.GetString(9),
        r.GetDecimal(10),
        r.GetDecimal(11),
        r.GetDecimal(12),
        r.IsDBNull(13) ? null : r.GetDecimal(13),
        r.IsDBNull(14) ? null : r.GetDecimal(14),
        r.GetDateTime(15),
        r.GetDateTime(16),
        []
    );

    private static object DbNullIfEmpty(string? value)
        => string.IsNullOrWhiteSpace(value) ? DBNull.Value : value.Trim();
}
