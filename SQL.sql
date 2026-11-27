USE [CBF_TEST]
GO

-- Registrar eventos de la rutina en las tablas compartidas de alertas.
-- La rutina CIERRE_PEDIDO_AUTOMATICO y sus suscriptores se habilitan desde la
-- configuración de alertas existente (canal de correo e intranet).
IF OBJECT_ID(N'dbo.SP_REGISTRAR_ALERTA_ORDENES_PENDIENTES', N'P') IS NULL
    EXEC(N'CREATE PROCEDURE dbo.SP_REGISTRAR_ALERTA_ORDENES_PENDIENTES AS BEGIN SET NOCOUNT ON; END')
GO

ALTER PROCEDURE dbo.SP_REGISTRAR_ALERTA_ORDENES_PENDIENTES
    @CODIGO_RUTINA          VARCHAR(50),
    @FECHA_REFERENCIA       DATE,
    @FECHA_DETECCION        DATETIME,
    @CANTIDAD_ORDENES       INT,
    @DETALLE_JSON           NVARCHAR(MAX),
    @TITULO                 VARCHAR(200),
    @MENSAJE                VARCHAR(1000),
    @ID_EVENTO              BIGINT OUTPUT,
    @EVENTO_NUEVO           BIT OUTPUT,
    @NOTIFICACIONES_CREADAS INT OUTPUT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @FECHA_REFERENCIA IS NULL OR @CANTIDAD_ORDENES IS NULL OR @CANTIDAD_ORDENES < 1
    BEGIN
        RAISERROR('La fecha y cantidad de órdenes deben ser válidas.', 16, 1);
        RETURN;
    END;

    IF NULLIF(LTRIM(RTRIM(@CODIGO_RUTINA)), '') IS NULL
       OR NULLIF(LTRIM(RTRIM(@TITULO)), '') IS NULL
       OR NULLIF(LTRIM(RTRIM(@MENSAJE)), '') IS NULL
    BEGIN
        RAISERROR('El código de rutina, título y mensaje son obligatorios.', 16, 1);
        RETURN;
    END;

    DECLARE @ID_RUTINA INT;
    DECLARE @ID_EVENTO_EXISTENTE BIGINT;
    DECLARE @ID_BASE BIGINT;
    DECLARE @ID_NOTIFICACION_BASE BIGINT;
    DECLARE @RECURSO_BLOQUEO NVARCHAR(255);
    DECLARE @RESULTADO_BLOQUEO INT;
    DECLARE @CLAVE_DOCUMENTO VARCHAR(50);
    DECLARE @NOMBRE_EVENTO VARCHAR(200);

    SET @FECHA_DETECCION = COALESCE(@FECHA_DETECCION, GETDATE());
    SET @CLAVE_DOCUMENTO = LEFT(
        @CODIGO_RUTINA + '-' + CONVERT(CHAR(8), @FECHA_REFERENCIA, 112),
        50
    );
    SET @RECURSO_BLOQUEO = N'ALERTA_ORDENES_PENDIENTES|' + @CLAVE_DOCUMENTO;
    SET @NOMBRE_EVENTO =
        CAST(@CANTIDAD_ORDENES AS VARCHAR(20)) +
        ' orden(es) SAP abiertas pendientes de WMS';

    SET @ID_EVENTO = NULL;
    SET @EVENTO_NUEVO = 0;
    SET @NOTIFICACIONES_CREADAS = 0;

    DECLARE @DESTINATARIOS TABLE
    (
        ID_USUARIO VARCHAR(50) NOT NULL PRIMARY KEY
    );

    DECLARE @PENDIENTES TABLE
    (
        ID_USUARIO VARCHAR(50) NOT NULL PRIMARY KEY
    );

    BEGIN TRY
        BEGIN TRANSACTION;

        EXEC @RESULTADO_BLOQUEO = sys.sp_getapplock
            @Resource = @RECURSO_BLOQUEO,
            @LockMode = 'Exclusive',
            @LockOwner = 'Transaction',
            @LockTimeout = 15000;

        IF @RESULTADO_BLOQUEO < 0
        BEGIN
            RAISERROR('No se pudo reservar el registro diario de la alerta.', 16, 1);
        END;

        SELECT @ID_RUTINA = R.ID_RUTINA
        FROM dbo.ALERTA_RUTINA AS R WITH (UPDLOCK, HOLDLOCK)
        WHERE R.CODIGO_RUTINA = @CODIGO_RUTINA
          AND R.HABILITADO = 1
          AND R.ESTADO = 1
          AND R.CANAL_INTRANET = 1;

        IF @ID_RUTINA IS NULL
        BEGIN
            RAISERROR('La rutina no existe, está deshabilitada o tiene apagado el canal intranet.', 16, 1);
        END;

        SELECT @ID_EVENTO_EXISTENTE = E.ID_EVENTO
        FROM dbo.ALERTA_HISTORIAL_EVENTO AS E WITH (UPDLOCK, HOLDLOCK)
        WHERE E.ID_RUTINA = @ID_RUTINA
          AND E.CLAVE_DOCUMENTO = @CLAVE_DOCUMENTO
          AND E.LINEA_DOCUMENTO = 0;

        IF @ID_EVENTO_EXISTENTE IS NULL
        BEGIN
            -- Las tablas compartidas usan IDs manuales; el bloqueo evita colisiones.
            SELECT @ID_BASE = ISNULL(MAX(E.ID_EVENTO), 0)
            FROM dbo.ALERTA_HISTORIAL_EVENTO AS E WITH (TABLOCKX, HOLDLOCK);

            SET @ID_EVENTO = @ID_BASE + 1;

            INSERT INTO dbo.ALERTA_HISTORIAL_EVENTO
            (
                ID_EVENTO,
                ID_RUTINA,
                CLAVE_DOCUMENTO,
                LINEA_DOCUMENTO,
                NUMERO_DOCUMENTO,
                FECHA_DOCUMENTO,
                PROVEEDOR_CODIGO,
                PROVEEDOR_NOMBRE,
                ITEM_CODE,
                ITEM_NAME,
                PRECIO_COMPRA,
                COSTO_REGISTRADO,
                DIFERENCIA_MONTO,
                ALMACEN_CODIGO,
                ENV_WMS,
                DETALLE_JSON,
                FECHA_DETECCION
            )
            VALUES
            (
                @ID_EVENTO,
                @ID_RUTINA,
                @CLAVE_DOCUMENTO,
                0,
                @CLAVE_DOCUMENTO,
                @FECHA_REFERENCIA,
                NULL,
                NULL,
                'ORDENES_PENDIENTES',
                @NOMBRE_EVENTO,
                0,
                0,
                0,
                'VARIOS',
                'N',
                @DETALLE_JSON,
                @FECHA_DETECCION
            );

            SET @EVENTO_NUEVO = 1;
        END
        ELSE
        BEGIN
            SET @ID_EVENTO = @ID_EVENTO_EXISTENTE;
        END;

        INSERT INTO @DESTINATARIOS (ID_USUARIO)
        SELECT DISTINCT LOWER(LTRIM(RTRIM(S.ID_USUARIO)))
        FROM dbo.ALERTA_SUSCRIPTOR AS S WITH (HOLDLOCK)
        WHERE S.ID_RUTINA = @ID_RUTINA
          AND S.ESTADO = 1
          AND S.RECIBE_INTRANET = 1
          AND NULLIF(LTRIM(RTRIM(S.ID_USUARIO)), '') IS NOT NULL;

        INSERT INTO @PENDIENTES (ID_USUARIO)
        SELECT D.ID_USUARIO
        FROM @DESTINATARIOS AS D
        WHERE NOT EXISTS
        (
            SELECT 1
            FROM dbo.ALERTA_NOTIFICACION_INTRANET AS N WITH (UPDLOCK, HOLDLOCK)
            WHERE N.ID_EVENTO = @ID_EVENTO
              AND LOWER(LTRIM(RTRIM(N.ID_USUARIO))) = D.ID_USUARIO
        );

        IF EXISTS (SELECT 1 FROM @PENDIENTES)
        BEGIN
            SELECT @ID_NOTIFICACION_BASE = ISNULL(MAX(N.ID_NOTIFICACION), 0)
            FROM dbo.ALERTA_NOTIFICACION_INTRANET AS N WITH (TABLOCKX, HOLDLOCK);

            INSERT INTO dbo.ALERTA_NOTIFICACION_INTRANET
            (
                ID_NOTIFICACION,
                ID_EVENTO,
                ID_USUARIO,
                TITULO,
                MENSAJE,
                NIVEL_ALERTA,
                LEIDO,
                CONFIRMADO
            )
            SELECT
                @ID_NOTIFICACION_BASE + ROW_NUMBER() OVER (ORDER BY P.ID_USUARIO),
                @ID_EVENTO,
                P.ID_USUARIO,
                @TITULO,
                @MENSAJE,
                'WARNING',
                0,
                0
            FROM @PENDIENTES AS P;

            SET @NOTIFICACIONES_CREADAS = @@ROWCOUNT;
        END;

        COMMIT TRANSACTION;

        SELECT
            @ID_EVENTO AS ID_EVENTO,
            @EVENTO_NUEVO AS EVENTO_NUEVO,
            @NOTIFICACIONES_CREADAS AS NOTIFICACIONES_CREADAS;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0
            ROLLBACK TRANSACTION;

        DECLARE @MENSAJE_ERROR NVARCHAR(4000);
        SET @MENSAJE_ERROR = ERROR_MESSAGE();
        RAISERROR(@MENSAJE_ERROR, 16, 1);
        RETURN;
    END CATCH;
END;
GO
