using System.Data;
using System.Diagnostics;
using Microsoft.Data.Sqlite;

var connectionString = new SqliteConnectionStringBuilder
{
    DataSource = "smartshop-benchmark.db",
    Mode = SqliteOpenMode.ReadWriteCreate,
}.ToString();

using var connection = new SqliteConnection(connectionString);
connection.Open();

ExecuteNonQuery(connection, "PRAGMA journal_mode = WAL;");
ExecuteNonQuery(connection, "PRAGMA synchronous = NORMAL;");
ExecuteNonQuery(connection, "PRAGMA temp_store = MEMORY;");
ExecuteNonQuery(connection, "PRAGMA cache_size = -200000;");

CreateSchema(connection);
SeedData(connection);

Console.WriteLine("SmartShop benchmark initialized.");
Console.WriteLine();

var testCases = new List<QueryPair>
{
    new(
        Name: "Total sales per product",
        OriginalSql: @"
SELECT
    p.ProductId,
    p.ProductName,
    (
        SELECT SUM(s.QuantitySold)
        FROM Sales s
        WHERE s.ProductId = p.ProductId
    ) AS TotalUnitsSold
FROM Products p
ORDER BY TotalUnitsSold DESC, p.ProductName;",
        OptimizedSql: @"
WITH ProductSales AS (
    SELECT
        s.ProductId,
        SUM(s.QuantitySold) AS TotalUnitsSold
    FROM Sales s
    GROUP BY s.ProductId
)
SELECT
    p.ProductId,
    p.ProductName,
    COALESCE(ps.TotalUnitsSold, 0) AS TotalUnitsSold
FROM Products p
LEFT JOIN ProductSales ps
    ON ps.ProductId = p.ProductId
ORDER BY TotalUnitsSold DESC, p.ProductName;")
,
    new(
        Name: "Products above overall average sales",
        OriginalSql: @"
SELECT
    p.ProductName,
    agg.TotalUnits,
    agg.AvgUnitsPerSale,
    agg.MaxUnitsSingleSale
FROM Products p
JOIN (
    SELECT
        s.ProductId,
        SUM(s.QuantitySold) AS TotalUnits,
        AVG(CAST(s.QuantitySold AS REAL)) AS AvgUnitsPerSale,
        MAX(s.QuantitySold) AS MaxUnitsSingleSale
    FROM Sales s
    GROUP BY s.ProductId
) agg
    ON agg.ProductId = p.ProductId
WHERE agg.TotalUnits > (
    SELECT AVG(t.TotalUnits)
    FROM (
        SELECT SUM(s2.QuantitySold) AS TotalUnits
        FROM Sales s2
        GROUP BY s2.ProductId
    ) t
)
ORDER BY agg.TotalUnits DESC;",
        OptimizedSql: @"
WITH ProductSalesAgg AS (
    SELECT
        s.ProductId,
        SUM(s.QuantitySold) AS TotalUnits,
        AVG(CAST(s.QuantitySold AS REAL)) AS AvgUnitsPerSale,
        MAX(s.QuantitySold) AS MaxUnitsSingleSale
    FROM Sales s
    GROUP BY s.ProductId
),
ProductSalesAggWithOverallAvg AS (
    SELECT
        psa.ProductId,
        psa.TotalUnits,
        psa.AvgUnitsPerSale,
        psa.MaxUnitsSingleSale,
        AVG(psa.TotalUnits * 1.0) OVER () AS OverallAvgTotalUnits
    FROM ProductSalesAgg psa
)
SELECT
    p.ProductName,
    agg.TotalUnits,
    agg.AvgUnitsPerSale,
    agg.MaxUnitsSingleSale
FROM Products p
JOIN ProductSalesAggWithOverallAvg agg
    ON agg.ProductId = p.ProductId
WHERE agg.TotalUnits > agg.OverallAvgTotalUnits
ORDER BY agg.TotalUnits DESC;")
,
    new(
        Name: "Suppliers with most delayed deliveries",
        OriginalSql: @"
SELECT
    sup.SupplierId,
    sup.SupplierName,
    d.DelayCount
FROM Suppliers sup
JOIN (
    SELECT
        d1.SupplierId,
        COUNT(*) AS DelayCount
    FROM Deliveries d1
    WHERE d1.DeliveredDate > d1.ExpectedDate
    GROUP BY d1.SupplierId
) d
    ON d.SupplierId = sup.SupplierId
WHERE d.DelayCount = (
    SELECT MAX(mx.DelayCount)
    FROM (
        SELECT
            d2.SupplierId,
            COUNT(*) AS DelayCount
        FROM Deliveries d2
        WHERE d2.DeliveredDate > d2.ExpectedDate
        GROUP BY d2.SupplierId
    ) mx
);",
        OptimizedSql: @"
WITH SupplierDelayCounts AS (
    SELECT
        d.SupplierId,
        COUNT(*) AS DelayCount
    FROM Deliveries d
    WHERE d.DeliveredDate > d.ExpectedDate
    GROUP BY d.SupplierId
),
MaxDelay AS (
    SELECT MAX(DelayCount) AS MaxDelayCount
    FROM SupplierDelayCounts
)
SELECT
    sup.SupplierId,
    sup.SupplierName,
    sdc.DelayCount
FROM SupplierDelayCounts sdc
JOIN Suppliers sup
    ON sup.SupplierId = sdc.SupplierId
CROSS JOIN MaxDelay md
WHERE sdc.DelayCount = md.MaxDelayCount;")
};

var baselineResults = new Dictionary<string, List<string>>();
var baselineTimingMs = new Dictionary<string, double>();

Console.WriteLine("Running baseline queries (original versions, no added indexes)...");
foreach (var test in testCases)
{
    baselineResults[test.Name] = ExecuteAndCaptureRows(connection, test.OriginalSql);
    baselineTimingMs[test.Name] = BenchmarkMs(connection, test.OriginalSql, iterations: 12, warmup: 2);
}

CreateOptimizedIndexes(connection);

Console.WriteLine("Running optimized queries (rewritten versions + added indexes)...");
Console.WriteLine();

foreach (var test in testCases)
{
    Console.WriteLine($"=== {test.Name} ===");

    var optimizedRows = ExecuteAndCaptureRows(connection, test.OptimizedSql);
    var sameResults = ResultsEquivalent(baselineResults[test.Name], optimizedRows);
    Console.WriteLine($"Result match: {(sameResults ? "PASS" : "FAIL")}");

    var originalMs = baselineTimingMs[test.Name];
    var optimizedMs = BenchmarkMs(connection, test.OptimizedSql, iterations: 12, warmup: 2);

    var improvementPct = originalMs <= 0
        ? 0
        : ((originalMs - optimizedMs) / originalMs) * 100.0;

    Console.WriteLine($"Original avg:  {originalMs:F2} ms");
    Console.WriteLine($"Optimized avg: {optimizedMs:F2} ms");
    Console.WriteLine($"Time reduced:  {improvementPct:F2}%");
    Console.WriteLine();
}

Console.WriteLine("Benchmark complete.");

static void CreateSchema(SqliteConnection connection)
{
    ExecuteNonQuery(connection, @"
DROP TABLE IF EXISTS Sales;
DROP TABLE IF EXISTS Inventory;
DROP TABLE IF EXISTS Deliveries;
DROP TABLE IF EXISTS Products;
DROP TABLE IF EXISTS Suppliers;
DROP TABLE IF EXISTS Stores;

CREATE TABLE Stores (
    StoreId INTEGER PRIMARY KEY,
    StoreName TEXT NOT NULL,
    City TEXT
);

CREATE TABLE Suppliers (
    SupplierId INTEGER PRIMARY KEY,
    SupplierName TEXT NOT NULL,
    ContactEmail TEXT
);

CREATE TABLE Products (
    ProductId INTEGER PRIMARY KEY,
    ProductName TEXT NOT NULL,
    Category TEXT,
    SupplierId INTEGER,
    Price REAL NOT NULL,
    FOREIGN KEY (SupplierId) REFERENCES Suppliers(SupplierId)
);

CREATE TABLE Inventory (
    InventoryId INTEGER PRIMARY KEY,
    ProductId INTEGER NOT NULL,
    StoreId INTEGER NOT NULL,
    QuantityInStock INTEGER NOT NULL,
    LastUpdated TEXT,
    FOREIGN KEY (ProductId) REFERENCES Products(ProductId),
    FOREIGN KEY (StoreId) REFERENCES Stores(StoreId)
);

CREATE TABLE Sales (
    SaleId INTEGER PRIMARY KEY,
    ProductId INTEGER NOT NULL,
    StoreId INTEGER NOT NULL,
    QuantitySold INTEGER NOT NULL,
    SaleDate TEXT NOT NULL,
    FOREIGN KEY (ProductId) REFERENCES Products(ProductId),
    FOREIGN KEY (StoreId) REFERENCES Stores(StoreId)
);

CREATE TABLE Deliveries (
    DeliveryId INTEGER PRIMARY KEY,
    SupplierId INTEGER NOT NULL,
    ExpectedDate TEXT NOT NULL,
    DeliveredDate TEXT NOT NULL,
    UnitsDelivered INTEGER NOT NULL,
    FOREIGN KEY (SupplierId) REFERENCES Suppliers(SupplierId)
);
");
}

static void SeedData(SqliteConnection connection)
{
    var rng = new Random(42);

    using var transaction = connection.BeginTransaction();

    using (var cmd = connection.CreateCommand())
    {
        cmd.Transaction = transaction;
        cmd.CommandText = "INSERT INTO Stores (StoreId, StoreName, City) VALUES ($id, $name, $city);";
        var pId = cmd.CreateParameter(); pId.ParameterName = "$id"; cmd.Parameters.Add(pId);
        var pName = cmd.CreateParameter(); pName.ParameterName = "$name"; cmd.Parameters.Add(pName);
        var pCity = cmd.CreateParameter(); pCity.ParameterName = "$city"; cmd.Parameters.Add(pCity);

        for (var i = 1; i <= 25; i++)
        {
            pId.Value = i;
            pName.Value = $"Store {i}";
            pCity.Value = $"City {(i % 8) + 1}";
            cmd.ExecuteNonQuery();
        }
    }

    using (var cmd = connection.CreateCommand())
    {
        cmd.Transaction = transaction;
        cmd.CommandText = "INSERT INTO Suppliers (SupplierId, SupplierName, ContactEmail) VALUES ($id, $name, $email);";
        var pId = cmd.CreateParameter(); pId.ParameterName = "$id"; cmd.Parameters.Add(pId);
        var pName = cmd.CreateParameter(); pName.ParameterName = "$name"; cmd.Parameters.Add(pName);
        var pEmail = cmd.CreateParameter(); pEmail.ParameterName = "$email"; cmd.Parameters.Add(pEmail);

        for (var i = 1; i <= 40; i++)
        {
            pId.Value = i;
            pName.Value = $"Supplier {i}";
            pEmail.Value = $"supplier{i}@smartshop.test";
            cmd.ExecuteNonQuery();
        }
    }

    using (var cmd = connection.CreateCommand())
    {
        cmd.Transaction = transaction;
        cmd.CommandText = "INSERT INTO Products (ProductId, ProductName, Category, SupplierId, Price) VALUES ($id, $name, $category, $supplierId, $price);";
        var pId = cmd.CreateParameter(); pId.ParameterName = "$id"; cmd.Parameters.Add(pId);
        var pName = cmd.CreateParameter(); pName.ParameterName = "$name"; cmd.Parameters.Add(pName);
        var pCategory = cmd.CreateParameter(); pCategory.ParameterName = "$category"; cmd.Parameters.Add(pCategory);
        var pSupplierId = cmd.CreateParameter(); pSupplierId.ParameterName = "$supplierId"; cmd.Parameters.Add(pSupplierId);
        var pPrice = cmd.CreateParameter(); pPrice.ParameterName = "$price"; cmd.Parameters.Add(pPrice);

        for (var i = 1; i <= 1200; i++)
        {
            pId.Value = i;
            pName.Value = $"Product {i}";
            pCategory.Value = $"Category {(i % 12) + 1}";
            pSupplierId.Value = (i % 40) + 1;
            pPrice.Value = Math.Round(5 + rng.NextDouble() * 95, 2);
            cmd.ExecuteNonQuery();
        }
    }

    using (var cmd = connection.CreateCommand())
    {
        cmd.Transaction = transaction;
        cmd.CommandText = "INSERT INTO Inventory (InventoryId, ProductId, StoreId, QuantityInStock, LastUpdated) VALUES ($id, $productId, $storeId, $qty, $updated);";
        var pId = cmd.CreateParameter(); pId.ParameterName = "$id"; cmd.Parameters.Add(pId);
        var pProductId = cmd.CreateParameter(); pProductId.ParameterName = "$productId"; cmd.Parameters.Add(pProductId);
        var pStoreId = cmd.CreateParameter(); pStoreId.ParameterName = "$storeId"; cmd.Parameters.Add(pStoreId);
        var pQty = cmd.CreateParameter(); pQty.ParameterName = "$qty"; cmd.Parameters.Add(pQty);
        var pUpdated = cmd.CreateParameter(); pUpdated.ParameterName = "$updated"; cmd.Parameters.Add(pUpdated);

        var inventoryId = 1;
        for (var storeId = 1; storeId <= 25; storeId++)
        {
            for (var productId = 1; productId <= 1200; productId++)
            {
                pId.Value = inventoryId++;
                pProductId.Value = productId;
                pStoreId.Value = storeId;
                pQty.Value = rng.Next(0, 500);
                pUpdated.Value = DateTime.UtcNow.AddMinutes(-rng.Next(0, 60_000)).ToString("yyyy-MM-dd HH:mm:ss");
                cmd.ExecuteNonQuery();
            }
        }
    }

    using (var cmd = connection.CreateCommand())
    {
        cmd.Transaction = transaction;
        cmd.CommandText = "INSERT INTO Sales (SaleId, ProductId, StoreId, QuantitySold, SaleDate) VALUES ($id, $productId, $storeId, $qty, $date);";
        var pId = cmd.CreateParameter(); pId.ParameterName = "$id"; cmd.Parameters.Add(pId);
        var pProductId = cmd.CreateParameter(); pProductId.ParameterName = "$productId"; cmd.Parameters.Add(pProductId);
        var pStoreId = cmd.CreateParameter(); pStoreId.ParameterName = "$storeId"; cmd.Parameters.Add(pStoreId);
        var pQty = cmd.CreateParameter(); pQty.ParameterName = "$qty"; cmd.Parameters.Add(pQty);
        var pDate = cmd.CreateParameter(); pDate.ParameterName = "$date"; cmd.Parameters.Add(pDate);

        var start = new DateTime(2024, 1, 1);
        for (var saleId = 1; saleId <= 400_000; saleId++)
        {
            pId.Value = saleId;
            pProductId.Value = rng.Next(1, 1201);
            pStoreId.Value = rng.Next(1, 26);
            pQty.Value = rng.Next(1, 8);
            pDate.Value = start.AddDays(rng.Next(0, 730)).AddMinutes(rng.Next(0, 1440)).ToString("yyyy-MM-dd HH:mm:ss");
            cmd.ExecuteNonQuery();
        }
    }

    using (var cmd = connection.CreateCommand())
    {
        cmd.Transaction = transaction;
        cmd.CommandText = "INSERT INTO Deliveries (DeliveryId, SupplierId, ExpectedDate, DeliveredDate, UnitsDelivered) VALUES ($id, $supplierId, $expected, $delivered, $units);";
        var pId = cmd.CreateParameter(); pId.ParameterName = "$id"; cmd.Parameters.Add(pId);
        var pSupplierId = cmd.CreateParameter(); pSupplierId.ParameterName = "$supplierId"; cmd.Parameters.Add(pSupplierId);
        var pExpected = cmd.CreateParameter(); pExpected.ParameterName = "$expected"; cmd.Parameters.Add(pExpected);
        var pDelivered = cmd.CreateParameter(); pDelivered.ParameterName = "$delivered"; cmd.Parameters.Add(pDelivered);
        var pUnits = cmd.CreateParameter(); pUnits.ParameterName = "$units"; cmd.Parameters.Add(pUnits);

        var start = new DateTime(2024, 1, 1);
        for (var deliveryId = 1; deliveryId <= 120_000; deliveryId++)
        {
            var supplierId = rng.Next(1, 41);
            var expected = start.AddDays(rng.Next(0, 730));
            var delayDays = rng.Next(-2, 8);
            var delivered = expected.AddDays(delayDays);

            pId.Value = deliveryId;
            pSupplierId.Value = supplierId;
            pExpected.Value = expected.ToString("yyyy-MM-dd");
            pDelivered.Value = delivered.ToString("yyyy-MM-dd");
            pUnits.Value = rng.Next(10, 2000);
            cmd.ExecuteNonQuery();
        }
    }

    transaction.Commit();
}

static void CreateOptimizedIndexes(SqliteConnection connection)
{
    ExecuteNonQuery(connection, @"
CREATE INDEX IF NOT EXISTS IX_Sales_ProductId_SaleDate_StoreId
ON Sales (ProductId, SaleDate, StoreId);

CREATE INDEX IF NOT EXISTS IX_Sales_StoreId_SaleDate_ProductId
ON Sales (StoreId, SaleDate, ProductId);

CREATE INDEX IF NOT EXISTS IX_Inventory_ProductId_StoreId
ON Inventory (ProductId, StoreId);

CREATE INDEX IF NOT EXISTS IX_Products_SupplierId_ProductId
ON Products (SupplierId, ProductId);

CREATE INDEX IF NOT EXISTS IX_Deliveries_SupplierId_ExpectedDate_DeliveredDate
ON Deliveries (SupplierId, ExpectedDate, DeliveredDate);
");
}

static double BenchmarkMs(SqliteConnection connection, string sql, int iterations, int warmup)
{
    for (var i = 0; i < warmup; i++)
    {
        ExecuteAndCaptureRows(connection, sql);
    }

    var sw = new Stopwatch();
    sw.Start();

    for (var i = 0; i < iterations; i++)
    {
        ExecuteAndCaptureRows(connection, sql);
    }

    sw.Stop();
    return sw.Elapsed.TotalMilliseconds / iterations;
}

static List<string> ExecuteAndCaptureRows(SqliteConnection connection, string sql)
{
    using var cmd = connection.CreateCommand();
    cmd.CommandText = sql;

    using var reader = cmd.ExecuteReader();
    var rows = new List<string>(capacity: 2048);

    while (reader.Read())
    {
        var values = new object[reader.FieldCount];
        reader.GetValues(values);
        for (var i = 0; i < values.Length; i++)
        {
            if (values[i] is double d)
            {
                values[i] = Math.Round(d, 6);
            }
        }

        rows.Add(string.Join("|", values.Select(v => v?.ToString() ?? "NULL")));
    }

    return rows;
}

static bool ResultsEquivalent(List<string> a, List<string> b)
{
    if (a.Count != b.Count)
    {
        return false;
    }

    for (var i = 0; i < a.Count; i++)
    {
        if (!string.Equals(a[i], b[i], StringComparison.Ordinal))
        {
            return false;
        }
    }

    return true;
}

static void ExecuteNonQuery(SqliteConnection connection, string sql)
{
    using var cmd = connection.CreateCommand();
    cmd.CommandText = sql;
    cmd.ExecuteNonQuery();
}

internal sealed record QueryPair(string Name, string OriginalSql, string OptimizedSql);
