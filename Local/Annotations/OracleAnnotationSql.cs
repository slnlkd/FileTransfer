namespace RemoteFiles.Server;

internal static class OracleAnnotationSql
{
    private const string NoteColumn = "EXTEND_FIELD1";

    private const string ValidDictionaryItem = """
            FROM "RCMDB"."RpaDataItems" i
            JOIN "RCMDB"."RpaDataItemDetails" d ON d."ItemId" = i."Id"
            WHERE i."IsDeleted" = 0 AND d."IsDeleted" = 0
            """;

    private const string ResultFilter = """
        WHERE "EquipmentNo" = :equipment AND "AlignmentResult" = :result
          AND "AlignmentStartTime" >= :startDate AND "AlignmentStartTime" < :endDate
          AND TRIM("Parameter2") = :batch
        """;

    private const string ResultsTable = "\"RCMDB\".\"ProjectRpaAutoAlignmentResults\"";

    public const string SelectNgBatches = "SELECT DISTINCT TRUNC(\"AlignmentStartTime\"), \"Parameter2\" FROM \"RCMDB\".\"ProjectRpaAutoAlignmentResults\" " +
            "WHERE \"EquipmentNo\" = :equipmentNo AND \"AlignmentResult\" = :result " +
            "AND \"AlignmentStartTime\" >= :startUtc AND \"AlignmentStartTime\" < :endUtc AND \"Parameter2\" IS NOT NULL";

    private const string EquipmentTypes = """
        SELECT UPPER(TRIM(i."EquipmentNo")) AS equipment, MIN(TRIM(t."Name")) AS equipment_type
        FROM "RCMDB"."RpaEquipmentInfos" i
        JOIN "RCMDB"."RpaEquipmentTypes" t ON t."Id" = i."EquipmentTypeId"
        GROUP BY UPPER(TRIM(i."EquipmentNo"))
        """;

    public static string SelectNgImageExport(Transfer.Core.Remote.NgImageExportFilter filter) => $"""
        WITH equipment_types AS (
            {EquipmentTypes}
        ), batches AS (
            SELECT TRUNC(r."AlignmentStartTime") AS batch_day,
                   CASE UPPER(TO_NCHAR(e.equipment_type))
                       WHEN N'DS616' THEN N'616'
                       ELSE COALESCE(UPPER(TO_NCHAR(e.equipment_type)), N'未知机型')
                   END AS equipment_type,
                   UPPER(TRIM(r."EquipmentNo")) AS equipment, TRIM(r."Parameter2") AS batch,
                   TRIM(r."RecipeNo") AS recipe, TRIM(r."ServerName") AS server_name
            FROM {ResultsTable} r
            LEFT JOIN equipment_types e ON e.equipment = UPPER(TRIM(r."EquipmentNo"))
            WHERE r."AlignmentResult" = :pResult
              AND r."AlignmentStartTime" >= :pStart AND r."AlignmentStartTime" < :pEnd
              AND TRIM(r."EquipmentNo") IS NOT NULL AND TRIM(r."Parameter2") IS NOT NULL
              {(filter.EquipmentNo.Length > 0 ? """AND UPPER(TRIM(r."EquipmentNo")) = UPPER(:pEquipment)""" : "")}
              {(filter.RecipeNo.Length > 0 ? """AND INSTR(UPPER(TRIM(r."RecipeNo")), UPPER(:pRecipe)) > 0""" : "")}
        )
        SELECT DISTINCT batch_day, equipment_type, equipment, batch, recipe, server_name
        FROM batches
        {(filter.EquipmentType.Length > 0 ? "WHERE equipment_type = :pType" : "")}
        ORDER BY batch_day DESC, equipment_type, equipment, batch, recipe, server_name
        """;

    private const string AnnotationFields = "\"JOB_BATCH_NUMBER\",\"FAIL_TYPE\",\"FAIL_HANDLE_SOLUTION\",\"ANALYSIS_USER\",\"ANALYSIS_DATETIME\"," +
            "\"FILE_DIRECTORY\",\"" + NoteColumn + "\",\"EQP_TYPE\"";
    private const string AnnotationOrder = " ORDER BY \"ANALYSIS_DATETIME\" DESC NULLS LAST, \"ID\" DESC";

    public static string SelectHistory(string table, string? batch) => "SELECT " + AnnotationFields + ",\"ID\" FROM " + table + " " +
            "WHERE \"EQP_ID\" = :pEqp AND TRUNC(\"AUTOLINE_DATE\") = :pDate" +
            (batch is null ? "" : " AND TRIM(\"JOB_BATCH_NUMBER\") = :pBatch") + AnnotationOrder;

    public static string SelectReport(string table, bool filterEquipment) => SelectReport(table, filterEquipment, new());

    public static string SelectReport(string table, bool filterEquipment, Transfer.Core.Remote.RemoteAnnotationReportFilter filter) => "SELECT " + AnnotationFields +
            ",\"EQP_ID\",\"AUTOLINE_DATE\" FROM " + table +
            " WHERE \"AUTOLINE_DATE\" >= :pStart AND \"AUTOLINE_DATE\" < :pEnd" +
            (filterEquipment ? " AND INSTR(UPPER(\"EQP_ID\"), UPPER(:pEquipment)) > 0" : "") +
            (filter.EquipmentType.Length == 0 ? "" : Transfer.Core.Remote.RemoteAnnotationReportFilter.Is616(filter.EquipmentType)
                ? " AND (UPPER(TRIM(\"EQP_TYPE\")) IN (N'616',N'DS616') OR INSTR(N'/' || UPPER(REPLACE(\"FILE_DIRECTORY\", N'\\', N'/')), N'/DS616/') > 0 OR INSTR(N'/' || UPPER(REPLACE(\"FILE_DIRECTORY\", N'\\', N'/')), N'/616/') > 0)"
                : " AND INSTR(UPPER(\"EQP_TYPE\"), UPPER(:pType)) > 0") +
            (filter.Batch.Length > 0 ? " AND INSTR(UPPER(\"JOB_BATCH_NUMBER\"), UPPER(:pBatchFilter)) > 0" : "") +
            (filter.Person.Length > 0 ? " AND INSTR(UPPER(\"ANALYSIS_USER\"), UPPER(:pPerson)) > 0" : "") +
            (filter.Category.Length > 0 ? " AND INSTR(UPPER(\"FAIL_TYPE\"), UPPER(:pCategory)) > 0" : "") + AnnotationOrder;

    public static string SelectStatistics(string table) => $"""
        WITH ng_batches AS (
            SELECT DISTINCT "EquipmentNo" AS equipment, TRUNC("AlignmentStartTime") AS batch_day, UPPER(TRIM("Parameter2")) AS batch
            FROM {ResultsTable}
            WHERE "AlignmentResult" = :pResult AND "AlignmentStartTime" >= :pStartTime
              AND "AlignmentStartTime" < :pEndTime AND TRIM("Parameter2") IS NOT NULL
              AND "EquipmentNo" IS NOT NULL
        ), marked AS (
            SELECT "EQP_ID" AS equipment, TRUNC("AUTOLINE_DATE") AS batch_day, UPPER(TRIM("JOB_BATCH_NUMBER")) AS batch,
                   MIN(TRIM("EQP_TYPE")) AS equipment_type
            FROM {table}
            WHERE "AUTOLINE_DATE" >= :pStartDate AND "AUTOLINE_DATE" < :pEndDate
              AND TRIM("JOB_BATCH_NUMBER") IS NOT NULL
            GROUP BY "EQP_ID", TRUNC("AUTOLINE_DATE"), UPPER(TRIM("JOB_BATCH_NUMBER"))
        ), equipment_types AS (
            SELECT i."EquipmentNo" AS equipment, MIN(TRIM(t."Name")) AS equipment_type
            FROM "RCMDB"."RpaEquipmentInfos" i
            JOIN "RCMDB"."RpaEquipmentTypes" t ON t."Id" = i."EquipmentTypeId"
            GROUP BY i."EquipmentNo"
        ), classified AS (
            SELECT n.equipment, UPPER(COALESCE(TO_NCHAR(e.equipment_type), TO_NCHAR(m.equipment_type), N'未知机型')) AS equipment_type,
                   CASE WHEN m.batch IS NULL THEN 0 ELSE 1 END AS is_marked
            FROM ng_batches n
            LEFT JOIN marked m ON m.equipment = n.equipment AND m.batch_day = n.batch_day AND m.batch = n.batch
            LEFT JOIN equipment_types e ON e.equipment = n.equipment
        ), normalized AS (
            SELECT CASE WHEN equipment_type = N'DS616' THEN N'616' ELSE equipment_type END AS equipment_type, equipment, is_marked
            FROM classified
        )
        SELECT equipment_type, SUM(is_marked), COUNT(*) - SUM(is_marked), equipment
        FROM normalized GROUP BY equipment_type, equipment ORDER BY equipment_type, equipment
        """;

    public static string SelectAnnotatedBatches(string table) => "SELECT DISTINCT TRUNC(\"AUTOLINE_DATE\"), \"JOB_BATCH_NUMBER\" FROM " + table +
            " WHERE \"EQP_ID\" = :pEqp AND \"AUTOLINE_DATE\" >= :pStart AND \"AUTOLINE_DATE\" < :pEnd AND \"JOB_BATCH_NUMBER\" IS NOT NULL";

    public static string InsertAnnotation(string table) => "INSERT INTO " + table + " " +
            "(\"ID\",\"EQP_ID\",\"EQP_TYPE\",\"AUTOLINE_DATE\",\"JOB_BATCH_NUMBER\",\"ANALYSIS_USER\",\"ANALYSIS_DATETIME\"," +
            "\"FAIL_TYPE\",\"FAIL_HANDLE_SOLUTION\",\"FILE_DIRECTORY\",\"" + NoteColumn + "\") " +
            "VALUES (:pId,:pEqp,:pEqpType,:pDate,:pBatch,:pUser,SYSDATE,:pType,:pPlan,:pDir,:pNote)";

    private const string ImageRecordFilter =
            " WHERE \"EQP_ID\" = :pEqp AND TRUNC(\"AUTOLINE_DATE\") = :pDate AND TRIM(\"JOB_BATCH_NUMBER\") = :pBatch" +
            " AND LOWER(RTRIM(REPLACE(\"FILE_DIRECTORY\", CHR(92), '/'), '/')) = LOWER(:pDir)";

    public static string DeleteImageAnnotations(string table) => "DELETE FROM " + table + ImageRecordFilter;

    public static string LockAnnotationForUpdate(string table) =>
        "SELECT " + AnnotationFields + " FROM " + table + ImageRecordFilter + " AND \"ID\" = :pId FOR UPDATE";

    public static string UpdateAnnotation(string table) =>
        "UPDATE " + table + " SET \"FAIL_TYPE\" = :pType, \"FAIL_HANDLE_SOLUTION\" = :pPlan, \"" + NoteColumn + "\" = :pNote WHERE \"ID\" = :pId";

    public const string SelectDictionary = "SELECT i.\"ItemCode\", d.\"ItemValue\", d.\"ItemName\", d.\"Id\" " +
            "FROM \"RCMDB\".\"RpaDataItems\" i JOIN \"RCMDB\".\"RpaDataItemDetails\" d ON d.\"ItemId\" = i.\"Id\" " +
            "WHERE (UPPER(TRIM(i.\"ItemCode\")) = :pCategory OR UPPER(TRIM(i.\"ItemCode\")) = :pPlan OR UPPER(TRIM(i.\"ItemCode\")) = :pRemark) " +
            "AND i.\"IsDeleted\" = 0 AND d.\"IsDeleted\" = 0 " +
            "ORDER BY d.\"SortCode\", d.\"ItemName\"";

    public static string LocateResult(string keyExpression, bool lockRow = false, bool byId = false)
        => $"SELECT {keyExpression} FROM {ResultsTable} {ResultFilter}"
           + (byId ? $" AND {keyExpression} = :id" : "")
           + (lockRow ? " FOR UPDATE" : "");

    public static string LocateLatestResult(string keyExpression)
        => $"""{LocateResult(keyExpression)} ORDER BY "AlignmentStartTime" DESC, {keyExpression} DESC FETCH FIRST 1 ROW ONLY""";

    public static string UpdateSelectedResult(string keyExpression) => $"""
            UPDATE {ResultsTable} SET "Parameter3" = :category
            {ResultFilter} AND {keyExpression} = :id
            AND EXISTS (SELECT 1 {ValidDictionaryItem}
                AND UPPER(TRIM(i."ItemCode")) = :categoryCode AND d."Id" = :categoryId
                AND UPPER(TRIM(NVL(d."ItemName", d."ItemValue"))) = UPPER(:categoryName))
            AND EXISTS (SELECT 1 {ValidDictionaryItem}
                AND UPPER(TRIM(i."ItemCode")) = :planCode
                AND UPPER(TRIM(NVL(d."ItemName", d."ItemValue"))) = UPPER(:planName))
            """;

    public const string SelectCategoryId = """
            SELECT d."Id" FROM "RCMDB"."RpaDataItems" i
            JOIN "RCMDB"."RpaDataItemDetails" d ON d."ItemId" = i."Id"
            WHERE UPPER(TRIM(i."ItemCode")) = :code AND i."IsDeleted" = 0 AND d."IsDeleted" = 0
              AND UPPER(TRIM(NVL(d."ItemName", d."ItemValue"))) = UPPER(:name)
            """;

    public static string SelectRemainingCategory(string table) => $"""
            SELECT "FAIL_TYPE", "ID" FROM {table}
            WHERE "EQP_ID" = :equipment AND TRUNC("AUTOLINE_DATE") = :batchDate AND TRIM("JOB_BATCH_NUMBER") = :batch
            ORDER BY "ANALYSIS_DATETIME" DESC NULLS LAST, "ID" DESC FETCH FIRST 1 ROW ONLY
            """;

    public static string UpdateResult(string keyExpression) => $"UPDATE {ResultsTable} SET \"Parameter3\" = :category WHERE {keyExpression} = :id";
}
