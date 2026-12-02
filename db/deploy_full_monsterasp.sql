/* deploy_full_monsterasp.sql — Despliegue consolidado en MonsterASP.NET (SQL Server) */
/* Generado a partir de db/001_schema.sql, 002_procedures.sql, 003_triggers.sql, 004_seed.sql */
/* No contiene instrucciones USE; se ejecuta sobre la base de datos asignada por MonsterASP (ej. db12345). */
SET NOCOUNT ON;
GO

/* 001_schema.sql — Esquema físico de Inventario Ingrata (3FN)
   Idempotente: puede ejecutarse mas de una vez sin error. */

SET NOCOUNT ON;
SET XACT_ABORT ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID('dbo.Rol', 'U') IS NULL
CREATE TABLE dbo.Rol (
  Id TINYINT PRIMARY KEY,
  Nombre NVARCHAR(30) NOT NULL UNIQUE
);
GO

IF OBJECT_ID('dbo.Usuario', 'U') IS NULL
CREATE TABLE dbo.Usuario (
  Id INT IDENTITY PRIMARY KEY,
  Identificador NVARCHAR(50) NOT NULL UNIQUE,
  NombreCompleto NVARCHAR(120) NOT NULL,
  PasswordHash NVARCHAR(400) NOT NULL,
  RolId TINYINT NOT NULL REFERENCES dbo.Rol(Id),
  Activo BIT NOT NULL DEFAULT 1,
  SesionesRevocadas BIT NOT NULL DEFAULT 0,
  CreadoUtc DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME()
);
GO

IF OBJECT_ID('dbo.Marca', 'U') IS NULL
CREATE TABLE dbo.Marca (
  Id INT IDENTITY PRIMARY KEY,
  Nombre NVARCHAR(80) NOT NULL UNIQUE,
  Activo BIT NOT NULL DEFAULT 1
);
GO

IF OBJECT_ID('dbo.Categoria', 'U') IS NULL
CREATE TABLE dbo.Categoria (
  Id INT IDENTITY PRIMARY KEY,
  Nombre NVARCHAR(80) NOT NULL UNIQUE,
  Activo BIT NOT NULL DEFAULT 1
);
GO

IF OBJECT_ID('dbo.Producto', 'U') IS NULL
CREATE TABLE dbo.Producto (
  Id INT IDENTITY PRIMARY KEY,
  Sku NVARCHAR(40) NOT NULL UNIQUE,
  Nombre NVARCHAR(120) NOT NULL,
  MarcaId INT NOT NULL REFERENCES dbo.Marca(Id),
  CategoriaId INT NOT NULL REFERENCES dbo.Categoria(Id),
  Unidad NVARCHAR(20) NOT NULL,
  Activo BIT NOT NULL DEFAULT 1
);
GO

IF COLUMNPROPERTY(OBJECT_ID('dbo.Producto'), 'CodigoBarras', 'ColumnId') IS NULL
    ALTER TABLE dbo.Producto ADD CodigoBarras NVARCHAR(50) NULL;
GO

SET QUOTED_IDENTIFIER ON;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UX_Producto_CodigoBarras' AND object_id = OBJECT_ID('dbo.Producto'))
    CREATE UNIQUE INDEX UX_Producto_CodigoBarras ON dbo.Producto(CodigoBarras) WHERE CodigoBarras IS NOT NULL;
GO

IF OBJECT_ID('dbo.SaldoProducto', 'U') IS NULL
CREATE TABLE dbo.SaldoProducto (
  ProductoId INT PRIMARY KEY REFERENCES dbo.Producto(Id),
  Existencia INT NOT NULL DEFAULT 0 CONSTRAINT CK_Saldo_NoNegativo CHECK (Existencia >= 0)
);
GO

IF NOT EXISTS (SELECT 1 FROM sys.sequences WHERE name = 'SeqFolio')
CREATE SEQUENCE dbo.SeqFolio START WITH 1 INCREMENT BY 1;
GO

IF OBJECT_ID('dbo.Movimiento', 'U') IS NULL
CREATE TABLE dbo.Movimiento (
  Id BIGINT IDENTITY PRIMARY KEY,
  Folio NVARCHAR(20) NOT NULL UNIQUE,
  Tipo TINYINT NOT NULL CHECK (Tipo IN (1,2,3,4)),
  ProductoId INT NOT NULL REFERENCES dbo.Producto(Id),
  SkuSnapshot NVARCHAR(40) NOT NULL,
  UnidadSnapshot NVARCHAR(20) NOT NULL,
  Cantidad INT NOT NULL CHECK (Cantidad > 0),
  UsuarioId INT NOT NULL REFERENCES dbo.Usuario(Id),
  FechaUtc DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
  Proveedor NVARCHAR(120) NULL,
  Referencia NVARCHAR(120) NULL,
  Destino NVARCHAR(120) NULL,
  Motivo NVARCHAR(300) NULL,
  MovimientoOriginalId BIGINT NULL REFERENCES dbo.Movimiento(Id),
  RequestId UNIQUEIDENTIFIER NULL,
  CONSTRAINT CK_Mov_Datos CHECK (
    (Tipo = 1 AND Proveedor IS NOT NULL) OR
    (Tipo = 2 AND Destino   IS NOT NULL) OR
    (Tipo = 3 AND Motivo    IS NOT NULL) OR
    (Tipo = 4 AND Motivo    IS NOT NULL AND MovimientoOriginalId IS NOT NULL))
);
GO

SET QUOTED_IDENTIFIER ON;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UX_Mov_Original' AND object_id = OBJECT_ID('dbo.Movimiento'))
CREATE UNIQUE INDEX UX_Mov_Original ON dbo.Movimiento(MovimientoOriginalId) WHERE MovimientoOriginalId IS NOT NULL;
GO

SET QUOTED_IDENTIFIER ON;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UX_Mov_RequestId' AND object_id = OBJECT_ID('dbo.Movimiento'))
CREATE UNIQUE INDEX UX_Mov_RequestId ON dbo.Movimiento(RequestId) WHERE RequestId IS NOT NULL;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Mov_Producto_Fecha' AND object_id = OBJECT_ID('dbo.Movimiento'))
CREATE INDEX IX_Mov_Producto_Fecha ON dbo.Movimiento(ProductoId, FechaUtc DESC);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Mov_Tipo_Fecha' AND object_id = OBJECT_ID('dbo.Movimiento'))
CREATE INDEX IX_Mov_Tipo_Fecha ON dbo.Movimiento(Tipo, FechaUtc DESC);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Producto_Nombre' AND object_id = OBJECT_ID('dbo.Producto'))
CREATE INDEX IX_Producto_Nombre ON dbo.Producto(Nombre);
GO

IF OBJECT_ID('dbo.SesionRevocada', 'U') IS NULL
CREATE TABLE dbo.SesionRevocada (
  Jti UNIQUEIDENTIFIER PRIMARY KEY,
  ExpiraUtc DATETIME2 NOT NULL
);
GO

IF OBJECT_ID('dbo.Bitacora', 'U') IS NULL
CREATE TABLE dbo.Bitacora (
  Id BIGINT IDENTITY PRIMARY KEY,
  FechaUtc DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
  UsuarioId INT NULL REFERENCES dbo.Usuario(Id),
  Evento NVARCHAR(60) NOT NULL,
  Detalle NVARCHAR(400) NULL
);
GO

GO

/* 002_procedures.sql — Cierre atomico de movimientos y saldo (RF-13, RF-14)
   Codigos de error: 50001 saldo insuficiente, 50002 datos invalidos,
   50003 ya anulado o no anulable, 50004 no encontrado. */

SET NOCOUNT ON;
SET XACT_ABORT ON;
SET QUOTED_IDENTIFIER ON;
GO

CREATE OR ALTER PROCEDURE dbo.sp_RegistrarMovimiento
  @Tipo TINYINT,
  @ProductoId INT,
  @Cantidad INT,
  @UsuarioId INT,
  @Proveedor NVARCHAR(120) = NULL,
  @Referencia NVARCHAR(120) = NULL,
  @Destino NVARCHAR(120) = NULL,
  @Motivo NVARCHAR(300) = NULL,
  @RequestId UNIQUEIDENTIFIER = NULL,
  @Folio NVARCHAR(20) OUTPUT,
  @ExistenciaResultado INT OUTPUT
AS
BEGIN
  SET NOCOUNT ON;
  SET XACT_ABORT ON;

  IF @Tipo NOT IN (1, 2, 3) OR @Cantidad IS NULL OR @Cantidad <= 0
    THROW 50002, 'Datos invalidos', 1;

  IF @RequestId IS NOT NULL AND EXISTS (SELECT 1 FROM dbo.Movimiento WHERE RequestId = @RequestId)
  BEGIN
    SELECT @Folio = Folio FROM dbo.Movimiento WHERE RequestId = @RequestId;
    RETURN;
  END

  DECLARE @Sku NVARCHAR(40), @Unidad NVARCHAR(20);
  DECLARE @Delta INT = IIF(@Tipo = 1, @Cantidad, -@Cantidad);

  BEGIN TRAN;

    SELECT @Sku = Sku, @Unidad = Unidad
      FROM dbo.Producto
     WHERE Id = @ProductoId AND Activo = 1;

    IF @Sku IS NULL
    BEGIN
      ROLLBACK;
      THROW 50004, 'Producto inexistente o inactivo', 1;
    END

    UPDATE dbo.SaldoProducto WITH (UPDLOCK, ROWLOCK)
       SET Existencia = Existencia + @Delta
     WHERE ProductoId = @ProductoId AND Existencia + @Delta >= 0;

    IF @@ROWCOUNT = 0
    BEGIN
      ROLLBACK;
      THROW 50001, 'Saldo insuficiente', 1;
    END

    SELECT @ExistenciaResultado = Existencia
      FROM dbo.SaldoProducto
     WHERE ProductoId = @ProductoId;

    SET @Folio = CONCAT('MOV-', FORMAT(NEXT VALUE FOR dbo.SeqFolio, '000000'));

    INSERT dbo.Movimiento (Folio, Tipo, ProductoId, SkuSnapshot, UnidadSnapshot, Cantidad, UsuarioId,
                           Proveedor, Referencia, Destino, Motivo, RequestId)
    VALUES (@Folio, @Tipo, @ProductoId, @Sku, @Unidad, @Cantidad, @UsuarioId,
            @Proveedor, @Referencia, @Destino, @Motivo, @RequestId);

  COMMIT;
END
GO

CREATE OR ALTER PROCEDURE dbo.sp_AnularMovimiento
  @MovimientoId BIGINT,
  @UsuarioId INT,
  @Motivo NVARCHAR(300),
  @Folio NVARCHAR(20) OUTPUT
AS
BEGIN
  SET NOCOUNT ON;
  SET XACT_ABORT ON;

  IF @Motivo IS NULL OR LTRIM(RTRIM(@Motivo)) = ''
    THROW 50002, 'El motivo de anulacion es obligatorio', 1;

  DECLARE @TipoOriginal TINYINT, @ProductoId INT, @Cantidad INT;
  DECLARE @Sku NVARCHAR(40), @Unidad NVARCHAR(20), @OriginalRevertido BIT = 0;
  DECLARE @Delta INT;

  BEGIN TRAN;

    SELECT @TipoOriginal = Tipo, @ProductoId = ProductoId, @Cantidad = Cantidad,
           @Sku = SkuSnapshot, @Unidad = UnidadSnapshot
      FROM dbo.Movimiento WITH (UPDLOCK, ROWLOCK)
     WHERE Id = @MovimientoId;

    IF @TipoOriginal IS NULL
    BEGIN
      ROLLBACK;
      THROW 50004, 'Movimiento inexistente', 1;
    END

    IF @TipoOriginal = 4
    BEGIN
      ROLLBACK;
      THROW 50003, 'No se puede anular una anulacion', 1;
    END

    IF EXISTS (SELECT 1 FROM dbo.Movimiento WHERE MovimientoOriginalId = @MovimientoId)
    BEGIN
      ROLLBACK;
      THROW 50003, 'El movimiento ya fue anulado', 1;
    END

    -- Efecto de la reversión = −Δ(original): entrada resta, entrega/merma suman
    SET @Delta = IIF(@TipoOriginal = 1, -@Cantidad, @Cantidad);

    UPDATE dbo.SaldoProducto WITH (UPDLOCK, ROWLOCK)
       SET Existencia = Existencia + @Delta
     WHERE ProductoId = @ProductoId AND Existencia + @Delta >= 0;

    IF @@ROWCOUNT = 0
    BEGIN
      ROLLBACK;
      THROW 50001, 'Saldo insuficiente para anular: el movimiento original ya fue consumido', 1;
    END

    SET @Folio = CONCAT('MOV-', FORMAT(NEXT VALUE FOR dbo.SeqFolio, '000000'));

    INSERT dbo.Movimiento (Folio, Tipo, ProductoId, SkuSnapshot, UnidadSnapshot, Cantidad, UsuarioId,
                           Motivo, MovimientoOriginalId)
    VALUES (@Folio, 4, @ProductoId, @Sku, @Unidad, @Cantidad, @UsuarioId, @Motivo, @MovimientoId);

  COMMIT;
END
GO

GO

/* 003_triggers.sql — Inmutabilidad de Movimiento y Bitacora (RF-15) */

SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
GO

IF EXISTS (SELECT 1 FROM sys.triggers WHERE name = 'TR_Mov_Inmutable')
  DROP TRIGGER dbo.TR_Mov_Inmutable;
GO

CREATE TRIGGER dbo.TR_Mov_Inmutable
ON dbo.Movimiento
INSTEAD OF UPDATE, DELETE
AS
BEGIN
  SET NOCOUNT ON;
  THROW 50010, 'Los movimientos son inmutables', 1;
END
GO

IF EXISTS (SELECT 1 FROM sys.triggers WHERE name = 'TR_Bitacora_Inmutable')
  DROP TRIGGER dbo.TR_Bitacora_Inmutable;
GO

CREATE TRIGGER dbo.TR_Bitacora_Inmutable
ON dbo.Bitacora
INSTEAD OF UPDATE, DELETE
AS
BEGIN
  SET NOCOUNT ON;
  THROW 50010, 'La bitacora es inmutable', 1;
END
GO

GO

/* 004_seed.sql — Roles (obligatorios) y datos ficticios de desarrollo.
   NO se insertan usuarios con contraseña por defecto (RD-05 / definición de terminado). */

SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
GO

IF NOT EXISTS (SELECT 1 FROM dbo.Rol WHERE Id = 1)
  INSERT dbo.Rol (Id, Nombre) VALUES (1, 'Administrador');
IF NOT EXISTS (SELECT 1 FROM dbo.Rol WHERE Id = 2)
  INSERT dbo.Rol (Id, Nombre) VALUES (2, 'Almacenista');
IF NOT EXISTS (SELECT 1 FROM dbo.Rol WHERE Id = 3)
  INSERT dbo.Rol (Id, Nombre) VALUES (3, 'Barra');
IF NOT EXISTS (SELECT 1 FROM dbo.Rol WHERE Id = 4)
  INSERT dbo.Rol (Id, Nombre) VALUES (4, 'Socio');
GO

/* ---- Datos ficticios solo para desarrollo ---- */
IF NOT EXISTS (SELECT 1 FROM dbo.Marca)
BEGIN
  INSERT dbo.Marca (Nombre) VALUES
    ('Corona'), ('Modelo'), ('Jose Cuervo'), ('Bacardi'), ('Don Julio');
END
GO

IF NOT EXISTS (SELECT 1 FROM dbo.Categoria)
BEGIN
  INSERT dbo.Categoria (Nombre) VALUES
    ('Cerveza'), ('Destilado'), ('Refresco'), ('Vinagre'), ('Desechables');
END
GO

IF NOT EXISTS (SELECT 1 FROM dbo.Producto)
BEGIN
  INSERT dbo.Producto (Sku, Nombre, MarcaId, CategoriaId, Unidad)
  VALUES
    ('CER-COR-355', 'Corona Extra 355 ml', 1, 1, 'botella'),
    ('CER-MOD-355', 'Modelo Especial 355 ml', 2, 1, 'botella'),
    ('DES-JC-750',  'Jose Cuervo Especial 750 ml', 3, 2, 'botella'),
    ('DES-BAC-750', 'Bacardi Blanco 750 ml', 4, 2, 'botella'),
    ('DES-DJ-750',  'Don Julio Blanco 750 ml', 5, 2, 'botella'),
    ('REF-COCA-600','Coca-Cola 600 ml', 1, 3, 'botella'),
    ('DES-VIN-1L',  'Vinagre blanco 1 L', 2, 4, 'botella'),
    ('DES-COP-50',  'Vaso plastico 500 ml', 3, 5, 'caja');

  INSERT dbo.SaldoProducto (ProductoId, Existencia)
  SELECT Id, 0 FROM dbo.Producto;
END
GO

GO
