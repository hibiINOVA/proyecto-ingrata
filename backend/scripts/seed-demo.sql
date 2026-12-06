/*======================================================================
  seed-demo.sql — Datos de demostración para "La Ingrata" (contexto México)
  ======================================================================
  - Idempotente: se puede ejecutar varias veces sin duplicar datos.
  - Poblado mediante SQL directo (respecta restricciones de BD) para poder
    asignar fechas en las últimas 4 semanas (el SP de la API solo acepta
    "ahora").
  - No toca el usuario bootstrap `admin` (RolId=1) ni los hashes existentes.
  - Movimiento es inmutable (trigger INSTEAD OF DELETE/UPDATE): las altas
    son acumulativas; una reejecución no duplica (guardia por lote).

  Ejecución (sqlcmd dentro del contenedor db):
    docker exec -i ingrata-db /opt/mssql-tools18/bin/sqlcmd ^
      -S localhost -U sa -P 'Ing_rata2026!' -C -d Ingrata -i /scripts/seed-demo.sql

  Credenciales demo:
    admin        / DemoAdmin.123   (Administrador, ya existente)
    operador     / DemoOper.123    (Almacenista, creado por este script)
======================================================================*/

SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
GO

/*----------------------------------------------------------------------
  0. Ajuste de esquema (drift): asegurar columna SesionesRevocadas.
     La tabla Usuario de este entorno fue creada por un esquema previo
     que no la incluía y el login falla sin ella.
----------------------------------------------------------------------*/
IF NOT EXISTS (
    SELECT 1 FROM sys.columns
    WHERE object_id = OBJECT_ID('dbo.Usuario') AND name = 'SesionesRevocadas'
)
BEGIN
    ALTER TABLE dbo.Usuario ADD SesionesRevocadas BIT NOT NULL DEFAULT 0;
    PRINT 'Columna SesionesRevocadas agregada a dbo.Usuario.';
END
ELSE
    PRINT 'Columna SesionesRevocadas ya existe en dbo.Usuario.';
GO

/*----------------------------------------------------------------------
  1. Usuarios: operador/vendedor (Almacenista). No se toca `admin`.
----------------------------------------------------------------------*/
IF NOT EXISTS (SELECT 1 FROM dbo.Usuario WHERE Identificador = 'operador')
BEGIN
    INSERT dbo.Usuario (Identificador, NombreCompleto, PasswordHash, RolId, Activo, SesionesRevocadas, CreadoUtc)
    VALUES (
        'operador',
        'Operador Demo',
        'PBKDF2|100000|bl3Q+ZvI5aGhoMwkcSZo7g==|dUSCD9kZSnVDr9Lgn1U4VepoqbkBNofxp/Zn1y254Cs=',
        2,                 -- Almacenista
        1,
        0,
        SYSUTCDATETIME()
    );
    PRINT 'Usuario operador creado.';
END
ELSE
    PRINT 'Usuario operador ya existe.';
GO

/*----------------------------------------------------------------------
  2. Marcas (idempotentes por nombre)
----------------------------------------------------------------------*/
DECLARE @marcas TABLE (Nombre NVARCHAR(80));
INSERT @marcas VALUES
('Tecate'), ('Heineken'), ('Pepsi'), ('Ciel'), ('Lala'),
('Sabritas'), ('Ace'), ('Santa Clara'), ('Ariel'), ('Nestlé');

MERGE dbo.Marca AS t
USING (SELECT Nombre FROM @marcas) AS s (Nombre)
ON t.Nombre = s.Nombre
WHEN NOT MATCHED THEN
    INSERT (Nombre, Activo) VALUES (s.Nombre, 1);
GO

/*----------------------------------------------------------------------
  3. Categorías (idempotentes por nombre)
----------------------------------------------------------------------*/
DECLARE @categorias TABLE (Nombre NVARCHAR(80));
INSERT @categorias VALUES
('Agua'), ('Lácteos'), ('Snacks'), ('Abarrotes'), ('Limpieza');

MERGE dbo.Categoria AS t
USING (SELECT Nombre FROM @categorias) AS s (Nombre)
ON t.Nombre = s.Nombre
WHEN NOT MATCHED THEN
    INSERT (Nombre, Activo) VALUES (s.Nombre, 1);
GO

/*----------------------------------------------------------------------
  4. Productos (idempotentes por SKU). Se añaden los que faltan.
----------------------------------------------------------------------*/
IF NOT EXISTS (SELECT 1 FROM dbo.Producto WHERE Sku = 'CER-TEC-355')
BEGIN
    INSERT dbo.Producto (Sku, CodigoBarras, Nombre, MarcaId, CategoriaId, Unidad, Activo)
    SELECT v.Sku, v.CodigoBarras, v.Nombre,
           (SELECT Id FROM dbo.Marca  WHERE Nombre = v.Marca),
           (SELECT Id FROM dbo.Categoria WHERE Nombre = v.Categoria),
           v.Unidad, 1
    FROM (VALUES
        ('CER-TEC-355',  '7501010355007', 'Tecate 355 ml',                        'Tecate',        'Cerveza',           'botella'),
        ('CER-HEI-330',  '7622300330014', 'Heineken 330 ml',                      'Heineken',      'Cerveza',           'botella'),
        ('REF-PEPS-600', '7501010600017', 'Pepsi 600 ml',                         'Pepsi',         'Refresco',          'botella'),
        ('AGU-CIE-600',  '7501010600109', 'Ciel agua mineral 600 ml',             'Ciel',          'Agua',              'botella'),
        ('AGU-CIE-1L',   '7501010100050', 'Ciel agua mineral 1 L',                'Ciel',          'Agua',              'botella'),
        ('LAC-LAL-1L',   '7501010010052', 'Lala leche entera 1 L',                'Lala',          'Lácteos',           'botella'),
        ('SNA-SAB-150',  '7501010150053', 'Sabritas papas saladas 150 g',         'Sabritas',      'Snacks',            'paquete'),
        ('SNA-DOR-45',   '7501010045056', 'Doritos nachos queso 45 g',            'Sabritas',      'Snacks',            'paquete'),
        ('BAR-ACE-1L',   '7501010010014', 'Aceite vegetal Ace 1 L',               'Ace',           'Abarrotes',         'botella'),
        ('BAR-ARR-1K',   '7501010100012', 'Arroz grano blanco Santa Clara 1 kg',  'Santa Clara',   'Abarrotes',         'bolsa'),
        ('LIM-ARI-2L',   '7501010020028', 'Ariel detergente ropa 2 L',            'Ariel',         'Limpieza',          'bolsa'),
        ('LIM-CLO-1L',   '7501010010038', 'Cloro Ariel 1 L',                      'Ariel',         'Limpieza',          'botella'),
        ('BEB-NES-CAF',  '7501010020042', 'Nescafé café soluble 200 g',           'Nestlé',        'Abarrotes',         'frasco')
    ) AS v(Sku, CodigoBarras, Nombre, Marca, Categoria, Unidad);

    INSERT dbo.SaldoProducto (ProductoId, Existencia)
    SELECT p.Id, 0 FROM dbo.Producto p
    WHERE p.Sku IN ('CER-TEC-355','CER-HEI-330','REF-PEPS-600','AGU-CIE-600','AGU-CIE-1L',
                    'LAC-LAL-1L','SNA-SAB-150','SNA-DOR-45','BAR-ACE-1L','BAR-ARR-1K',
                    'LIM-ARI-2L','LIM-CLO-1L','BEB-NES-CAF')
      AND NOT EXISTS (SELECT 1 FROM dbo.SaldoProducto s WHERE s.ProductoId = p.Id);
    PRINT 'Productos y saldos iniciales creados.';
END
ELSE
    PRINT 'Productos de demo ya existen.';
GO

/*----------------------------------------------------------------------
  5. Saldos estratégicos (stock final para la demo)
     - Saludable: mayoría
     - Bajo (< mínimo): Pepsi 5, Ciel 600 ml 3, Aceite 6, Ariel 4
     - Agotado (=0): Lala leche 1 L, Sabritas 150 g
----------------------------------------------------------------------*/
UPDATE s
SET Existencia = v.Existencia
FROM dbo.SaldoProducto s
JOIN dbo.Producto p ON p.Id = s.ProductoId
JOIN (VALUES
    ('CER-COR-355',  48), ('CER-MOD-355', 42), ('CER-TEC-355', 35), ('CER-HEI-330', 28),
    ('DES-JC-750',   12), ('DES-BAC-750',  8), ('DES-DJ-750',   6),
    ('REF-COCA-600', 60), ('REF-PEPS-600',  5),                  -- bajo
    ('AGU-CIE-600',  3),  ('AGU-CIE-1L',  24),                   -- bajo
    ('DES-VIN-1L',  30), ('DES-COP-50',  15),
    ('LAC-LAL-1L',   0),                                          -- agotado
    ('SNA-SAB-150',  0),  ('SNA-DOR-45', 18),                    -- agotado
    ('BAR-ACE-1L',   6),  ('BAR-ARR-1K', 22),                    -- bajo
    ('LIM-ARI-2L',   4),  ('LIM-CLO-1L', 30),                    -- bajo
    ('BEB-NES-CAF',  14)
) AS v(Sku, Existencia) ON p.Sku = v.Sku;
GO

/*----------------------------------------------------------------------
  6. Movimientos históricos (últimas 4 semanas hasta hoy 2026-12-06).
     Guardia por lote: si ya existe el folio DMOV-001, no se vuelve a insertar.
     FechaUtc en pasado (UTC; MX es UTC-6). Folios determinísticos DMOV-###.
----------------------------------------------------------------------*/
IF NOT EXISTS (SELECT 1 FROM dbo.Movimiento WHERE Folio = 'DMOV-001')
BEGIN
    INSERT dbo.Movimiento (Folio, Tipo, ProductoId, SkuSnapshot, UnidadSnapshot, Cantidad,
                           UsuarioId, FechaUtc, Proveedor, Destino, Motivo, RequestId)
    SELECT v.Folio, v.Tipo,
           (SELECT Id FROM dbo.Producto WHERE Sku = v.Sku),
           (SELECT Sku FROM dbo.Producto WHERE Sku = v.Sku),
           (SELECT Unidad FROM dbo.Producto WHERE Sku = v.Sku),
           v.Cantidad,
           (SELECT Id FROM dbo.Usuario WHERE Identificador = v.Usuario),
           v.FechaUtc,
           v.Proveedor, v.Destino, v.Motivo, NULL
    FROM (VALUES
        /* Semana 1: 2026-11-09 a 2026-11-15 */
        ('DMOV-001', 1, 'CER-COR-355', 120, 'admin',  '2026-11-09 14:00:00', 'Distribuidora Centro', NULL, NULL),
        ('DMOV-002', 1, 'CER-MOD-355', 100, 'admin',  '2026-11-09 14:05:00', 'Cervecería México', NULL, NULL),
        ('DMOV-003', 1, 'REF-COCA-600', 150, 'admin', '2026-11-09 14:10:00', 'Bebidas Refrescantes', NULL, NULL),
        ('DMOV-004', 1, 'AGU-CIE-1L',  60, 'admin',  '2026-11-10 10:00:00', 'Aguas Ciel', NULL, NULL),
        ('DMOV-005', 2, 'CER-COR-355',  18, 'operador','2026-11-10 16:30:00', NULL, 'Barra Centro', 'Venta barra'),
        ('DMOV-006', 2, 'REF-COCA-600',  25, 'operador','2026-11-10 17:00:00', NULL, 'Mesa 5', 'Venta salón'),
        ('DMOV-007', 2, 'CER-MOD-355',  12, 'operador','2026-11-11 12:15:00', NULL, 'Barra Centro', 'Venta barra'),
        ('DMOV-008', 3, 'DES-JC-750',   2, 'admin',   '2026-11-12 09:00:00', NULL, NULL, 'Rotura de botella'),
        ('DMOV-009', 1, 'DES-DJ-750',   30, 'admin',  '2026-11-12 11:00:00', 'Licores del Sur', NULL, NULL),
        ('DMOV-010', 2, 'DES-JC-750',   4, 'operador','2026-11-13 19:45:00', NULL, 'Mesa 12', 'Venta destilado'),
        /* Semana 2: 2026-11-16 a 2026-11-22 */
        ('DMOV-011', 1, 'REF-PEPS-600', 80, 'admin', '2026-11-16 09:30:00', 'Bebidas Refrescantes', NULL, NULL),
        ('DMOV-012', 1, 'AGU-CIE-600',  40, 'admin', '2026-11-16 09:35:00', 'Aguas Ciel', NULL, NULL),
        ('DMOV-013', 2, 'REF-PEPS-600', 15, 'operador','2026-11-17 14:20:00', NULL, 'Mesa 3', 'Venta salón'),
        ('DMOV-014', 2, 'AGU-CIE-600',  12, 'operador','2026-11-17 15:00:00', NULL, 'Barra Centro', 'Venta barra'),
        ('DMOV-015', 1, 'CER-TEC-355',  90, 'admin',  '2026-11-18 10:00:00', 'Cervecería México', NULL, NULL),
        ('DMOV-016', 2, 'CER-TEC-355',  30, 'operador','2026-11-19 18:10:00', NULL, 'Terraza', 'Venta terraza'),
        ('DMOV-017', 2, 'CER-HEI-330',  18, 'operador','2026-11-20 20:00:00', NULL, 'Barra Centro', 'Venta barra'),
        ('DMOV-018', 3, 'DES-BAC-750',  1, 'admin',   '2026-11-21 08:30:00', NULL, NULL, 'Filtro dañado'),
        ('DMOV-019', 1, 'LAC-LAL-1L',  40, 'admin',  '2026-11-21 11:00:00', 'Lala Distribución', NULL, NULL),
        ('DMOV-020', 2, 'LAC-LAL-1L',  10, 'operador','2026-11-22 12:00:00', NULL, 'Mesa 8', 'Venta salón'),
        /* Semana 3: 2026-11-23 a 2026-11-29 */
        ('DMOV-021', 1, 'DES-COP-50',  40, 'admin', '2026-11-23 09:00:00', 'Desechables MX', NULL, NULL),
        ('DMOV-022', 2, 'DES-COP-50',  15, 'operador','2026-11-24 13:30:00', NULL, 'Evento privado', 'Venta evento'),
        ('DMOV-023', 2, 'DES-COP-50',  10, 'operador','2026-11-25 14:00:00', NULL, 'Barra Centro', 'Venta barra'),
        ('DMOV-024', 1, 'BAR-ACE-1L',  20, 'admin', '2026-11-25 10:00:00', 'Aceites del Golfo', NULL, NULL),
        ('DMOV-025', 2, 'BAR-ACE-1L',  4,  'operador','2026-11-26 11:15:00', NULL, 'Cocina', 'Uso cocina'),
        ('DMOV-026', 1, 'SNA-DOR-45',  30, 'admin', '2026-11-26 14:00:00', 'Sabritas Distribución', NULL, NULL),
        ('DMOV-027', 2, 'SNA-DOR-45',  6,  'operador','2026-11-27 16:45:00', NULL, 'Mostrador', 'Venta mostrador'),
        ('DMOV-028', 1, 'LIM-CLO-1L',  50, 'admin', '2026-11-28 09:00:00', 'Limpieza Pro', NULL, NULL),
        ('DMOV-029', 2, 'LIM-CLO-1L',  10, 'admin', '2026-11-29 10:00:00', NULL, 'Limpieza', 'Uso bodega'),
        ('DMOV-030', 1, 'BEB-NES-CAF', 30, 'admin', '2026-11-29 11:00:00', 'Nestlé México', NULL, NULL),
        /* Semana 4: 2026-11-30 a 2026-12-06 (incluye hoy) */
        ('DMOV-031', 1, 'CER-COR-355', 60, 'admin', '2026-11-30 09:00:00', 'Cervecería México', NULL, NULL),
        ('DMOV-032', 2, 'CER-COR-355', 22, 'operador','2026-12-01 19:00:00', NULL, 'Barra Centro', 'Venta barra'),
        ('DMOV-033', 1, 'REF-COCA-600', 70, 'admin', '2026-12-02 09:30:00', 'Bebidas Refrescantes', NULL, NULL),
        ('DMOV-034', 2, 'REF-COCA-600', 30, 'operador','2026-12-03 14:00:00', NULL, 'Mesa 7', 'Venta salón'),
        ('DMOV-035', 2, 'REF-PEPS-600', 10, 'operador','2026-12-03 15:30:00', NULL, 'Mesa 2', 'Venta salón'),
        ('DMOV-036', 2, 'AGU-CIE-600', 15, 'operador','2026-12-04 10:00:00', NULL, 'Barra Centro', 'Venta barra'),
        ('DMOV-037', 2, 'CER-TEC-355', 20, 'operador','2026-12-04 18:30:00', NULL, 'Terraza', 'Venta terraza'),
        ('DMOV-038', 2, 'CER-HEI-330', 14, 'operador','2026-12-05 20:15:00', NULL, 'Barra Centro', 'Venta barra'),
        ('DMOV-039', 1, 'LIM-ARI-2L',  25, 'admin', '2026-12-05 09:00:00', 'Limpieza Pro', NULL, NULL),
        ('DMOV-040', 2, 'LIM-ARI-2L',  6,  'admin', '2026-12-06 08:00:00', NULL, 'Limpieza', 'Uso bodega'),
        ('DMOV-041', 1, 'SNA-SAB-150', 25, 'admin', '2026-12-06 09:00:00', 'Sabritas Distribución', NULL, NULL),
        ('DMOV-042', 2, 'SNA-SAB-150',  8, 'operador','2026-12-06 10:30:00', NULL, 'Mostrador', 'Venta mostrador'),
        ('DMOV-043', 2, 'DES-DJ-750',  3, 'admin', '2026-12-06 11:00:00', NULL, 'VIP', 'Venta premium'),
        ('DMOV-044', 2, 'DES-BAC-750',  2, 'operador','2026-12-06 11:30:00', NULL, 'Mesa 1', 'Venta salón')
    ) AS v(Folio, Tipo, Sku, Cantidad, Usuario, FechaUtc, Proveedor, Destino, Motivo);
    PRINT 'Movimientos históricos insertados.';
END
ELSE
    PRINT 'Movimientos de demo ya existen (no se duplican).';
GO

/*----------------------------------------------------------------------
  7. Reversiones (anulaciones) para demostrar la anulación de movimientos.
     Se insertan después de los movimientos para poder referenciar su Id.
----------------------------------------------------------------------*/
IF NOT EXISTS (SELECT 1 FROM dbo.Movimiento WHERE Folio = 'DMOV-REV-001')
BEGIN
    /* Anula la entrada DMOV-009 (Don Julio 30) -> resta 30 */
    INSERT dbo.Movimiento (Folio, Tipo, ProductoId, SkuSnapshot, UnidadSnapshot, Cantidad,
                           UsuarioId, FechaUtc, Motivo, MovimientoOriginalId, RequestId)
    SELECT 'DMOV-REV-001', 4,
           (SELECT Id FROM dbo.Producto WHERE Sku = 'DES-DJ-750'),
           (SELECT Sku FROM dbo.Producto WHERE Sku = 'DES-DJ-750'),
           (SELECT Unidad FROM dbo.Producto WHERE Sku = 'DES-DJ-750'),
           30,
           (SELECT Id FROM dbo.Usuario WHERE Identificador = 'admin'),
           '2026-11-13 10:00:00',
            'Error de facturación: duplicado',
           (SELECT Id FROM dbo.Movimiento WHERE Folio = 'DMOV-009'),
           NULL;

    /* Anula la entrega DMOV-013 (Pepsi 15) -> suma 15 */
    INSERT dbo.Movimiento (Folio, Tipo, ProductoId, SkuSnapshot, UnidadSnapshot, Cantidad,
                           UsuarioId, FechaUtc, Motivo, MovimientoOriginalId, RequestId)
    SELECT 'DMOV-REV-002', 4,
           (SELECT Id FROM dbo.Producto WHERE Sku = 'REF-PEPS-600'),
           (SELECT Sku FROM dbo.Producto WHERE Sku = 'REF-PEPS-600'),
           (SELECT Unidad FROM dbo.Producto WHERE Sku = 'REF-PEPS-600'),
           15,
           (SELECT Id FROM dbo.Usuario WHERE Identificador = 'admin'),
           '2026-11-18 09:00:00',
            'Cliente canceló pedido',
           (SELECT Id FROM dbo.Movimiento WHERE Folio = 'DMOV-013'),
           NULL;
    PRINT 'Reversiones (anulaciones) insertadas.';
END
ELSE
    PRINT 'Reversiones de demo ya existen.';
GO

PRINT 'Seed de demostración completado.';
