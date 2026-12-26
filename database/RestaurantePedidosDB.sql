-- =====================================================================
-- SISTEMA DE PEDIDOS DE RESTAURANTE - BASE DE DATOS SQL SERVER
-- Compatible con: SQL Server 2019 / 2022 / 2025 / Express / LocalDB
-- Puedes ejecutar este script directamente en SSMS (o dejar que la
-- aplicación web lo cree automáticamente al iniciar).
-- =====================================================================

IF DB_ID(N'RestaurantePedidosDB') IS NULL
BEGIN
    CREATE DATABASE RestaurantePedidosDB;
END
GO

USE RestaurantePedidosDB;
GO

-- 1. Tabla de Categorías (ordenadas para mostrar en el menú)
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
GO

-- 2. Tabla de Productos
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
GO

-- 3. Tabla de Pedidos (Cabecera)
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
GO

IF COL_LENGTH(N'dbo.Pedidos', N'MontoRecibido') IS NULL
    ALTER TABLE dbo.Pedidos ADD MontoRecibido DECIMAL(10,2) NULL;
IF COL_LENGTH(N'dbo.Pedidos', N'Vuelto') IS NULL
    ALTER TABLE dbo.Pedidos ADD Vuelto DECIMAL(10,2) NULL;
GO

-- 4. Tabla de Detalle de Pedidos (Líneas con snapshot de precio y nombre)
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
GO

-- 5. Vista de resumen de pedidos para consultas rápidas en SSMS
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
GO

-- 6. Datos semilla de Categorías (solo si la tabla está vacía)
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
GO

-- 7. Datos semilla de Productos (solo si la tabla está vacía)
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
    -- Sándwiches
    (@CatSand, N'Sándwich de Pollo Deshilachado', N'Pan francés crocante, pollo jugoso, apio, lechuga y mayonesa casera.', 14.50, N'🥪', 1, 1, 8),
    (@CatSand, N'Club Sándwich Triple',           N'Triple pan de molde con pollo, jamón, queso edam, huevo, tocino y papas al hilo.', 22.00, N'🥪', 1, 1, 12),
    (@CatSand, N'Sándwich Mixto Especial',        N'Jamón inglés, queso fundido, tomate y toque de orégano en pan tostado.', 12.00, N'🧀', 1, 0, 7),
    (@CatSand, N'Sándwich de Chicharrón Criollo', N'Panceta crocante, camote frito y salsa criolla fresca con hierbabuena.', 18.50, N'🥖', 1, 1, 10),
    (@CatSand, N'Sándwich Caprese en Ciabatta',   N'Mozzarella fresca, tomate confitado, albahaca y pesto de la casa.', 16.00, N'🌿', 1, 0, 8),

    -- Salchipapas
    (@CatSalc, N'Salchipapa Clásica',             N'Papas crocantes con hot dog frankfurter dorado y todas las cremas.', 15.00, N'🍟', 1, 1, 10),
    (@CatSalc, N'Salchipapa Especial',            N'Con doble salchicha, huevo frito, queso cheddar derretido y papas al hilo.', 19.50, N'🍳', 1, 1, 12),
    (@CatSalc, N'Salchipapa a lo Pobre',          N'Papas fritas, salchicha, chorizo, plátano maduro, huevo y ensalada.', 23.00, N'🔥', 1, 0, 14),
    (@CatSalc, N'Salchipapa Royal con Pollo',     N'Papas nativas, pollo grillado en tiras, tocino crocante y salsa golf.', 24.50, N'👑', 1, 1, 14),
    (@CatSalc, N'Salchipapa Familiar',            N'Porción grande para compartir (3-4 personas) con salsas variadas.', 36.00, N'🍱', 1, 0, 16),

    -- Hamburguesas
    (@CatHamb, N'Hamburguesa Clásica',            N'Carne 100% res a la parrilla, lechuga, tomate, cebolla y papas fritas.', 17.00, N'🍔', 1, 0, 12),
    (@CatHamb, N'Hamburguesa Royal',              N'Carne artesanal, queso cheddar, huevo frito, tocino ahumado y papas.', 21.50, N'🍔', 1, 1, 14),
    (@CatHamb, N'Hamburguesa Doble Cheese Bacon', N'Doble carne, doble queso fundido, tocino crocante y salsa BBQ.', 26.00, N'🥓', 1, 1, 15),
    (@CatHamb, N'Crispy Chicken Burger',          N'Pechuga empanizada extra crocante, coleslaw y salsa tártara.', 20.00, N'🐔', 1, 0, 13),

    -- Bebidas Heladas
    (@CatBHel, N'Limonada Frozen',                N'Limón recién exprimido granizado con hielo frappé bien helado.', 9.50, N'🍋', 1, 1, 5),
    (@CatBHel, N'Frappé de Café Mocha',           N'Espresso helado licuado con chocolate, leche fría y crema batida.', 13.50, N'🧋', 1, 1, 6),
    (@CatBHel, N'Milkshake de Oreo',              N'Helado de vainilla, leche helada y galletas Oreo trituradas.', 14.00, N'🥤', 1, 1, 6),
    (@CatBHel, N'Milkshake de Fresa',             N'Cremoso batido helado de fresas naturales con topping de fresa.', 13.50, N'🍓', 1, 0, 6),
    (@CatBHel, N'Smoothie de Mango y Maracuyá',   N'Fruta tropical congelada, toque de miel y hielo molido.', 12.00, N'🥭', 1, 0, 5),
    (@CatBHel, N'Maracuyá Frozen',                N'Pulpa de maracuyá natural bien helada al punto exacto de dulzor.', 10.00, N'🧊', 1, 0, 5),

    -- Bebidas Frías
    (@CatBFri, N'Chicha Morada (Vaso 500 ml)',    N'Elaborada en casa con maíz morado, piña, manzana, canela y limón.', 7.00, N'🍇', 1, 1, 2),
    (@CatBFri, N'Chicha Morada (Jarra 1 L)',      N'Ideal para compartir en mesa, bien refrigerada.', 16.00, N'🫗', 1, 0, 3),
    (@CatBFri, N'Gaseosa Helada 500 ml',          N'Inca Kola, Coca-Cola o Sprite (indicar sabor en notas).', 6.00, N'🥤', 1, 0, 1),
    (@CatBFri, N'Té Helado de Durazno',           N'Infusión fría refrescante con notas naturales de durazno.', 7.50, N'🍑', 1, 0, 2),
    (@CatBFri, N'Jugo de Naranja Natural',        N'100% naranja recién exprimida servida fría.', 9.00, N'🍊', 1, 0, 4),
    (@CatBFri, N'Agua Mineral sin Gas 600 ml',    N'Botella bien fría.', 4.50, N'💧', 1, 0, 1),

    -- Acompañamientos
    (@CatAcom, N'Tequeños de Queso (6 und)',      N'Acompañados con salsa guacamole cremosa.', 14.00, N'🥟', 1, 1, 9),
    (@CatAcom, N'Alitas BBQ (6 und)',             N'Bañadas en salsa barbecue ahumada con papas fritas.', 21.00, N'🍗', 1, 1, 14),
    (@CatAcom, N'Porción de Papas Fritas',        N'Papas doradas crocantes con sal marina y cremas.', 9.00, N'🍟', 1, 0, 8),
    (@CatAcom, N'Nuggets de Pollo (8 und)',       N'Crujientes por fuera, tiernos por dentro, con honey mustard.', 15.00, N'🍤', 1, 0, 10),

    -- Postres
    (@CatPost, N'Brownie con Helado',             N'Brownie tibio de chocolate con bola de helado de vainilla.', 13.00, N'🍫', 1, 1, 5),
    (@CatPost, N'Cheesecake de Fresa',            N'Porción cremosa con base de galleta y coulis de fresa.', 12.50, N'🍰', 1, 0, 3),
    (@CatPost, N'Churros Rellenos (4 und)',       N'Espolvoreados con azúcar y canela, rellenos de manjar.', 10.50, N'🍩', 1, 0, 6);
END
GO

-- Consultas de ejemplo para revisar pedidos en SSMS:
-- SELECT * FROM dbo.vw_ResumenPedidos ORDER BY FechaCreacion DESC;
-- SELECT * FROM dbo.DetallePedidos ORDER BY PedidoId DESC;
