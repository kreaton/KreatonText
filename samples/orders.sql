-- Orders per customer, last 90 days
CREATE TABLE dbo.Orders (
    OrderId     INT IDENTITY PRIMARY KEY,
    CustomerId  INT NOT NULL REFERENCES dbo.Customers(CustomerId),
    Amount      DECIMAL(12, 2) NOT NULL DEFAULT 0,
    CreatedAt   DATETIME2 NOT NULL
);

CREATE VIEW dbo.TopCustomers AS
SELECT TOP 10 c.Name, COUNT(*) AS Orders, SUM(o.Amount) AS Total
FROM dbo.Customers c
JOIN dbo.Orders o ON o.CustomerId = c.CustomerId
WHERE o.CreatedAt > DATEADD(day, -90, SYSUTCDATETIME()) AND c.Country = 'DK'
GROUP BY c.Name
ORDER BY Total DESC;
