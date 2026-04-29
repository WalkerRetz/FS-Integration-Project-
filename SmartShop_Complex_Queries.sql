-- SmartShop Inventory System
-- Activity 3: Optimized Queries (joins, subqueries, indexing)

/*
Assumed base tables from SmartShop_Basic.sql:
- Stores(StoreId, StoreName, City)
- Suppliers(SupplierId, SupplierName, ContactEmail)
- Products(ProductId, ProductName, Category, SupplierId, Price)
- Inventory(InventoryId, ProductId, StoreId, QuantityInStock, LastUpdated)
- Sales(SaleId, ProductId, StoreId, QuantitySold, SaleDate)

Optional advanced table used in delay analysis:
- Deliveries(DeliveryId, SupplierId, ExpectedDate, DeliveredDate, UnitsDelivered)
*/

-- ==================================================
-- Optimization 1: Add indexes for frequent joins/groups/sorts
-- SQL Server syntax with safe existence checks
-- ==================================================
IF NOT EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = 'IX_Sales_ProductId_SaleDate_StoreId'
            AND object_id = OBJECT_ID('Sales')
)
CREATE INDEX IX_Sales_ProductId_SaleDate_StoreId
ON Sales (ProductId, SaleDate, StoreId)
INCLUDE (QuantitySold);

IF NOT EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = 'IX_Sales_StoreId_SaleDate_ProductId'
            AND object_id = OBJECT_ID('Sales')
)
CREATE INDEX IX_Sales_StoreId_SaleDate_ProductId
ON Sales (StoreId, SaleDate, ProductId)
INCLUDE (QuantitySold);

IF NOT EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = 'IX_Inventory_ProductId_StoreId'
            AND object_id = OBJECT_ID('Inventory')
)
CREATE INDEX IX_Inventory_ProductId_StoreId
ON Inventory (ProductId, StoreId)
INCLUDE (QuantityInStock);

IF NOT EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = 'IX_Products_SupplierId_ProductId'
            AND object_id = OBJECT_ID('Products')
)
CREATE INDEX IX_Products_SupplierId_ProductId
ON Products (SupplierId, ProductId)
INCLUDE (ProductName);

IF OBJECT_ID('Deliveries') IS NOT NULL
AND NOT EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = 'IX_Deliveries_SupplierId_ExpectedDate_DeliveredDate'
            AND object_id = OBJECT_ID('Deliveries')
)
CREATE INDEX IX_Deliveries_SupplierId_ExpectedDate_DeliveredDate
ON Deliveries (SupplierId, ExpectedDate, DeliveredDate);

-- ==================================================
-- 1) Multi-table JOIN: Products + Sales + Suppliers (+ Stores)
-- Display: ProductName, SaleDate, StoreLocation, UnitsSold
-- ==================================================
SELECT
    p.ProductName,
    sa.SaleDate,
    st.City AS StoreLocation,
    sa.QuantitySold AS UnitsSold
FROM Sales sa
JOIN Products p
    ON sa.ProductId = p.ProductId
LEFT JOIN Suppliers sup
    ON p.SupplierId = sup.SupplierId
JOIN Stores st
    ON sa.StoreId = st.StoreId
ORDER BY sa.SaleDate, p.ProductName;


-- ==================================================
-- 2) Product sales by date and store
-- ==================================================
SELECT
    CAST(sa.SaleDate AS DATE) AS SaleDay,
    st.StoreId,
    st.StoreName,
    p.ProductId,
    p.ProductName,
    SUM(sa.QuantitySold) AS TotalUnitsSold
FROM Sales sa
JOIN Stores st
    ON sa.StoreId = st.StoreId
JOIN Products p
    ON sa.ProductId = p.ProductId
GROUP BY
    CAST(sa.SaleDate AS DATE),
    st.StoreId,
    st.StoreName,
    p.ProductId,
    p.ProductName
ORDER BY
    SaleDay,
    st.StoreName,
    p.ProductName;


-- ==================================================
-- 3) Subquery: Total sales for each product
-- ==================================================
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
ORDER BY TotalUnitsSold DESC, p.ProductName;


-- ==================================================
-- 4) Aggregation summary per product (SUM, AVG, MAX)
-- ==================================================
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
        AVG(CAST(s.QuantitySold AS DECIMAL(10,2))) AS AvgUnitsPerSale,
        MAX(s.QuantitySold) AS MaxUnitsSingleSale
    FROM Sales s
    GROUP BY s.ProductId
) agg
    ON agg.ProductId = p.ProductId
ORDER BY agg.TotalUnits DESC;


-- ==================================================
-- 5) Subquery + aggregate filter:
-- Products with total sales above overall average total sales per product
-- ==================================================
WITH ProductSalesAgg AS (
    SELECT
        s.ProductId,
        SUM(s.QuantitySold) AS TotalUnits,
        AVG(CAST(s.QuantitySold AS DECIMAL(10,2))) AS AvgUnitsPerSale,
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
        AVG(CAST(psa.TotalUnits AS DECIMAL(18,2))) OVER () AS OverallAvgTotalUnits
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
ORDER BY agg.TotalUnits DESC;


-- ==================================================
-- 6) Consolidated inventory across all stores
-- ==================================================
SELECT
    p.ProductId,
    p.ProductName,
    SUM(i.QuantityInStock) AS TotalStockAllStores
FROM Inventory i
JOIN Products p
    ON i.ProductId = p.ProductId
GROUP BY p.ProductId, p.ProductName
ORDER BY p.ProductName;


-- ==================================================
-- 7) Top-performing suppliers based on delivered stock
-- (Using current stock associated to supplier's products)
-- ==================================================
SELECT
    sup.SupplierId,
    sup.SupplierName,
    SUM(i.QuantityInStock) AS TotalDeliveredStock
FROM Inventory i
JOIN Products p
    ON i.ProductId = p.ProductId
JOIN Suppliers sup
    ON p.SupplierId = sup.SupplierId
GROUP BY sup.SupplierId, sup.SupplierName
ORDER BY TotalDeliveredStock DESC;


-- ==================================================
-- 8) Supplier(s) with most delayed deliveries
-- Requires Deliveries table
-- ==================================================
WITH SupplierDelayCounts AS (
    SELECT
        d.SupplierId,
        COUNT(*) AS DelayCount
    FROM Deliveries d
    WHERE d.DeliveredDate > d.ExpectedDate
    GROUP BY d.SupplierId
)
SELECT
    sup.SupplierId,
    sup.SupplierName,
    sdc.DelayCount
FROM SupplierDelayCounts sdc
JOIN Suppliers sup
    ON sup.SupplierId = sdc.SupplierId
ORDER BY sdc.DelayCount DESC;
