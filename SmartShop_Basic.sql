-- SmartShop Inventory System (Basic Version)
-- Simple starter schema + 5 basic queries

-- Drop tables if they already exist (optional)
DROP TABLE IF EXISTS Sales;
DROP TABLE IF EXISTS Inventory;
DROP TABLE IF EXISTS Products;
DROP TABLE IF EXISTS Suppliers;
DROP TABLE IF EXISTS Stores;

-- 1) Stores
CREATE TABLE Stores (
    StoreId INT PRIMARY KEY,
    StoreName VARCHAR(100) NOT NULL,
    City VARCHAR(100)
);

-- 2) Suppliers
CREATE TABLE Suppliers (
    SupplierId INT PRIMARY KEY,
    SupplierName VARCHAR(100) NOT NULL,
    ContactEmail VARCHAR(150)
);

-- 3) Products
CREATE TABLE Products (
    ProductId INT PRIMARY KEY,
    ProductName VARCHAR(100) NOT NULL,
    Category VARCHAR(100),
    SupplierId INT,
    Price DECIMAL(10,2) NOT NULL,
    FOREIGN KEY (SupplierId) REFERENCES Suppliers(SupplierId)
);

-- 4) Inventory (stock per product per store)
CREATE TABLE Inventory (
    InventoryId INT PRIMARY KEY,
    ProductId INT NOT NULL,
    StoreId INT NOT NULL,
    QuantityInStock INT NOT NULL,
    LastUpdated DATETIME,
    FOREIGN KEY (ProductId) REFERENCES Products(ProductId),
    FOREIGN KEY (StoreId) REFERENCES Stores(StoreId)
);

-- 5) Sales
CREATE TABLE Sales (
    SaleId INT PRIMARY KEY,
    ProductId INT NOT NULL,
    StoreId INT NOT NULL,
    QuantitySold INT NOT NULL,
    SaleDate DATETIME NOT NULL,
    FOREIGN KEY (ProductId) REFERENCES Products(ProductId),
    FOREIGN KEY (StoreId) REFERENCES Stores(StoreId)
);

-- Basic performance indexes
CREATE INDEX IX_Products_SupplierId ON Products(SupplierId);
CREATE INDEX IX_Inventory_ProductId ON Inventory(ProductId);
CREATE INDEX IX_Inventory_StoreId ON Inventory(StoreId);
CREATE INDEX IX_Sales_ProductId ON Sales(ProductId);
CREATE INDEX IX_Sales_StoreId ON Sales(StoreId);
CREATE INDEX IX_Sales_SaleDate ON Sales(SaleDate);


-- =====================
-- 5 Basic Queries
-- =====================

-- Query 1: Current stock in each store
SELECT
    s.StoreName,
    p.ProductName,
    i.QuantityInStock
FROM Inventory i
JOIN Stores s ON i.StoreId = s.StoreId
JOIN Products p ON i.ProductId = p.ProductId
ORDER BY s.StoreName, p.ProductName;

-- Query 2: Top-selling products
SELECT
    p.ProductName,
    SUM(sa.QuantitySold) AS TotalSold
FROM Sales sa
JOIN Products p ON sa.ProductId = p.ProductId
GROUP BY p.ProductName
ORDER BY TotalSold DESC;

-- Query 3: Low-stock products (threshold: less than 10)
SELECT
    s.StoreName,
    p.ProductName,
    i.QuantityInStock
FROM Inventory i
JOIN Stores s ON i.StoreId = s.StoreId
JOIN Products p ON i.ProductId = p.ProductId
WHERE i.QuantityInStock < 10
ORDER BY i.QuantityInStock ASC;

-- Query 4: Supplier for each product
SELECT
    p.ProductName,
    sup.SupplierName
FROM Products p
LEFT JOIN Suppliers sup ON p.SupplierId = sup.SupplierId
ORDER BY p.ProductName;

-- Query 5: Daily sales trend
SELECT
    CAST(sa.SaleDate AS DATE) AS SaleDay,
    SUM(sa.QuantitySold) AS TotalUnitsSold
FROM Sales sa
GROUP BY CAST(sa.SaleDate AS DATE)
ORDER BY SaleDay;
