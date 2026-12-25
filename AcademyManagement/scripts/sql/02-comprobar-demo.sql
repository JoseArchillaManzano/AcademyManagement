-- Solo lectura. Ejecutar contra academy_demo o una copia local.
BEGIN READ ONLY;
DO $$
BEGIN
    IF current_database() !~ '^academy_demo(_[a-z0-9]+)?$' THEN
        RAISE EXCEPTION 'Conecta primero a la base de demostración.';
    END IF;
END $$;
SELECT current_database() AS base, o."Slug" AS academia,
       (SELECT count(*) FROM "Student" s WHERE s."AcademyId" = o."Id") AS alumnos,
       (SELECT count(*) FROM "Teacher" t WHERE t."AcademyId" = o."Id") AS profesores,
       (SELECT count(*) FROM "ClassGroup" g WHERE g."AcademyId" = o."Id") AS grupos,
       (SELECT count(*) FROM "Classroom" r WHERE r."AcademyId" = o."Id") AS aulas,
       (SELECT count(*) FROM "ClassSession" s WHERE s."AcademyId" = o."Id") AS sesiones
FROM "Organizations" o WHERE o."Slug" = 'demo';

SELECT c."Year" AS año, c."Month" AS mes, c."Status" AS estado, count(*) AS cuotas
FROM "MonthlyCharge" c
JOIN "Organizations" o ON o."Id" = c."AcademyId"
WHERE o."Slug" = 'demo'
GROUP BY c."Year", c."Month", c."Status" ORDER BY 1, 2, 3;

SELECT p."PaymentDate" AS fecha, p."Method" AS metodo, p."Status" AS estado,
       count(*) AS movimientos, sum(p."Amount") AS importe
FROM "Payment" p
JOIN "Organizations" o ON o."Id" = p."AcademyId"
WHERE o."Slug" = 'demo'
GROUP BY p."PaymentDate", p."Method", p."Status" ORDER BY 1, 2, 3;

SELECT (SELECT count(*) FROM "Enrollment" e WHERE e."AcademyId" = o."Id") AS matriculas,
       (SELECT count(*) FROM "AttendanceMark" a WHERE a."AcademyId" = o."Id") AS asistencias,
       (SELECT count(*) FROM "RecoveryCredit" r WHERE r."AcademyId" = o."Id") AS derechos_recuperacion,
       (SELECT count(*) FROM "Expense" e WHERE e."AcademyId" = o."Id") AS gastos,
       (SELECT count(*) FROM "TeacherSettlement" t WHERE t."AcademyId" = o."Id") AS liquidaciones_docentes,
       (SELECT count(*) FROM "TeacherPayment" t WHERE t."AcademyId" = o."Id") AS pagos_docentes,
       (SELECT count(*) FROM "CompensationApplication" c WHERE c."AcademyId" = o."Id" AND c."RefundMethod" IS NOT NULL AND c."ReversedAt" IS NULL) AS devoluciones,
       (SELECT count(*) FROM "FinancialPeriod" f WHERE f."AcademyId" = o."Id" AND f."IsClosed") AS periodos_cerrados
FROM "Organizations" o WHERE o."Slug" = 'demo';
COMMIT;
