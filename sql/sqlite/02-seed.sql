-- Se executa dupa 01-schema.sql (o singura data)

INSERT INTO Categories (CategoryId, Name)
VALUES
    (1, 'Electronice'),
    (2, 'Chei'),
    (3, 'Documente'),
    (4, 'Imbracaminte si accesorii'),
    (5, 'Rechizite si carti'),
    (6, 'Altele');

INSERT INTO Locations (LocationId, Name)
VALUES
    (1, 'Amfiteatrul 1 (Stoilow)'),
    (2, 'Amfiteatrul 2 (Pompeiu)'),
    (3, 'Sala 3'),
    (4, 'Sala 5'),
    (5, 'Sala 8'),
    (6, 'Sala 120'),
    (7, 'Sala 216'),
    (8, 'Laborator L-119'),
    (9, 'Laborator L-121D'),
    (10, 'Laborator L-201'),
    (11, 'Laborator L-218'),
    (12, 'Laborator L-221A'),
    (13, 'Laborator L-221C'),
    (14, 'Laborator L-302A'),
    (15, 'Laborator L-303'),
    (16, 'Laborator L-305'),
    (17, 'Laborator L-308'),
    (18, 'Laborator L-321'),
    (19, 'Laborator L-322');

-- Verificarea datelor introduse.

SELECT CategoryId, Name
FROM Categories
ORDER BY CategoryId;

SELECT LocationId, Name
FROM Locations
ORDER BY LocationId;
