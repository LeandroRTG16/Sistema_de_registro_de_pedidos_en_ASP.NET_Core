# Sabor Urbano — Gestor de Pedidos para Restaurante (ASP.NET Core + SQL Server)

Sistema web full stack para gestionar pedidos de un restaurante (sándwiches, salchipapas, hamburguesas, bebidas heladas, bebidas frías, acompañamientos y postres), con **registro real en Microsoft SQL Server**.

## Características principales

- **Menú ordenado por categorías** (`Sándwiches`, `Salchipapas`, `Hamburguesas`, `Bebidas Heladas`, `Bebidas Frías`, `Acompañamientos`, `Postres`) con buscador instantáneo (tecla `/`), filtro de disponibles y etiquetas de tiempo de preparación.
- **Comanda / Carrito en vivo**: cantidades, notas por producto (*sin cebolla*, *poco hielo*, *todas las cremas*), tipo de atención (`Mesa`, `Para llevar`, `Delivery`), método de pago (`Efectivo`, `Yape / Plin`, `Tarjeta`, `Transferencia`), descuento y cálculo automático en servidor dentro de una **transacción SQL**.
- **Gestión de pedidos**: cambia estados (`Pendiente` → `En preparación` → `Listo` → `Entregado` / `Cancelado`), filtra por estado/tipo/búsqueda y genera **ticket imprimible**.
- **Administración del menú**: agrega categorías y productos, edita precios o marca ítems como agotados directamente en SQL Server.
- **Resumen y diagnóstico SQL**: métricas del día, ranking de productos más vendidos, ventas por categoría e indicador en tiempo real de conexión a SQL Server.

## Tecnologías

- **Backend**: ASP.NET Core 10 Minimal API (`C#`) + `Microsoft.Data.SqlClient`
- **Base de datos**: Microsoft SQL Server (`(localdb)\MSSQLLocalDB` por defecto, compatible con Express / Developer / SQL Server 2019–2025)
- **Frontend**: HTML5, CSS3 moderno y JavaScript ES6 servido desde `wwwroot/`

## Cómo ejecutarlo

1. **Doble clic en** `iniciar.bat`  
   *O desde la terminal:*
   ```powershell
   sqllocaldb start MSSQLLocalDB
   dotnet run --launch-profile http
   ```
2. Abre en tu navegador: **http://localhost:5080**

La aplicación **crea automáticamente** la base de datos `RestaurantePedidosDB`, sus tablas y el menú inicial al arrancar.

## Cómo inspeccionar la base de datos en SQL Server Management Studio (SSMS)

1. Abre **SSMS** y conéctate a:
   - **Server name**: `(localdb)\MSSQLLocalDB`
   - **Authentication**: `Windows Authentication`
2. Despliega `Databases` → `RestaurantePedidosDB`.
3. Tablas creadas:
   - `dbo.Categorias`
   - `dbo.Productos`
   - `dbo.Pedidos`
   - `dbo.DetallePedidos`
   - Vista: `dbo.vw_ResumenPedidos`

También tienes el script SQL completo en `database/RestaurantePedidosDB.sql` por si prefieres crearla manualmente en otro servidor.

## Cómo conectar a otro SQL Server (Express, completo o con usuario `sa`)

Edita `ConnectionStrings:SqlServer` en `appsettings.json`:

- **SQL Server Express (Windows Auth):**
  ```json
  "SqlServer": "Server=.\\SQLEXPRESS;Database=RestaurantePedidosDB;Trusted_Connection=True;TrustServerCertificate=True;"
  ```
- **SQL Server con usuario y contraseña:**
  ```json
  "SqlServer": "Server=localhost;Database=RestaurantePedidosDB;User Id=sa;Password=TU_PASSWORD;TrustServerCertificate=True;"
  ```
