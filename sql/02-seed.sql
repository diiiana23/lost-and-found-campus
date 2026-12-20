-- Se executa dupa 01-schema.sql (o singura data)

INSERT INTO dbo.Categories (CategoryId, Name)
VALUES
    (1, N'Electronice'),
    (2, N'Chei'),
    (3, N'Documente'),
    (4, N'Imbracaminte si accesorii'),
    (5, N'Rechizite si carti'),
    (6, N'Altele');
GO

INSERT INTO dbo.Locations (LocationId, Name)
VALUES
    (1, N'Amfiteatrul 1 (Stoilow)'),
    (2, N'Amfiteatrul 2 (Pompeiu)'),
    (3, N'Sala 3'),
    (4, N'Sala 5'),
    (5, N'Sala 8'),
    (6, N'Sala 120'),
    (7, N'Sala 216'),
    (8, N'Laborator L-119'),
    (9, N'Laborator L-121D'),
    (10, N'Laborator L-201'),
    (11, N'Laborator L-218'),
    (12, N'Laborator L-221A'),
    (13, N'Laborator L-221C'),
    (14, N'Laborator L-302A'),
    (15, N'Laborator L-303'),
    (16, N'Laborator L-305'),
    (17, N'Laborator L-308'),
    (18, N'Laborator L-321'),
    (19, N'Laborator L-322');
GO

-- Verificarea datelor introduse.

SELECT CategoryId, Name
FROM dbo.Categories
ORDER BY CategoryId;

SELECT LocationId, Name
FROM dbo.Locations
ORDER BY LocationId;
GO