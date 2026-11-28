/* Run against HumanToSqlDemo. The seed is deterministic and covers current and prior-year dates. */
IF DB_NAME() <> N'HumanToSqlDemo'
    THROW 50000, 'Select the HumanToSqlDemo database before running this script.', 1;
GO

CREATE TABLE dbo.Customers
(
    customer_id   INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Customers PRIMARY KEY,
    customer_name NVARCHAR(120) NOT NULL,
    city          NVARCHAR(80) NOT NULL,
    country       NVARCHAR(80) NOT NULL CONSTRAINT DF_Customers_country DEFAULT N'India',
    created_at    DATETIME2(0) NOT NULL CONSTRAINT DF_Customers_created_at DEFAULT SYSUTCDATETIME()
);

CREATE TABLE dbo.Products
(
    product_id   INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Products PRIMARY KEY,
    product_name NVARCHAR(120) NOT NULL,
    category     NVARCHAR(80) NOT NULL,
    price        DECIMAL(12,2) NOT NULL CONSTRAINT CK_Products_price CHECK (price >= 0)
);

CREATE TABLE dbo.Orders
(
    order_id     INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Orders PRIMARY KEY,
    customer_id  INT NOT NULL,
    order_date   DATE NOT NULL,
    status       NVARCHAR(30) NOT NULL,
    total_amount DECIMAL(14,2) NOT NULL CONSTRAINT CK_Orders_total_amount CHECK (total_amount >= 0),
    CONSTRAINT FK_Orders_Customers FOREIGN KEY (customer_id) REFERENCES dbo.Customers(customer_id)
);

CREATE TABLE dbo.Order_Items
(
    item_id    INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Order_Items PRIMARY KEY,
    order_id   INT NOT NULL,
    product_id INT NOT NULL,
    quantity   INT NOT NULL CONSTRAINT CK_Order_Items_quantity CHECK (quantity > 0),
    unit_price DECIMAL(12,2) NOT NULL CONSTRAINT CK_Order_Items_unit_price CHECK (unit_price >= 0),
    CONSTRAINT FK_Order_Items_Orders FOREIGN KEY (order_id) REFERENCES dbo.Orders(order_id),
    CONSTRAINT FK_Order_Items_Products FOREIGN KEY (product_id) REFERENCES dbo.Products(product_id),
    CONSTRAINT UQ_Order_Items_order_product UNIQUE (order_id, product_id)
);

CREATE INDEX IX_Orders_customer_date ON dbo.Orders(customer_id, order_date);
CREATE INDEX IX_Order_Items_product ON dbo.Order_Items(product_id);
GO

INSERT dbo.Customers (customer_name, city, country, created_at) VALUES
(N'Aarav Sharma',N'Bhubaneswar',N'India','2024-01-15'),
(N'Ananya Das',N'Cuttack',N'India','2024-02-18'),
(N'Rohan Patnaik',N'Puri',N'India','2024-03-02'),
(N'Priya Mohanty',N'Bhubaneswar',N'India','2024-03-22'),
(N'Kabir Singh',N'New Delhi',N'India','2024-04-10'),
(N'Meera Reddy',N'Hyderabad',N'India','2024-05-09'),
(N'Ishaan Das',N'Rourkela',N'India','2024-05-19'),
(N'Saanvi Nayak',N'Cuttack',N'India','2024-06-11'),
(N'Vihaan Rao',N'Bengaluru',N'India','2024-07-06'),
(N'Aditya Behera',N'Bhubaneswar',N'India','2024-08-01'),
(N'Neha Kulkarni',N'Mumbai',N'India','2024-08-17'),
(N'Arjun Das',N'Puri',N'India','2024-09-25'),
(N'Tara Mishra',N'Kolkata',N'India','2024-10-03'),
(N'Kiran Sahu',N'Sambalpur',N'India','2025-01-12'),
(N'Zoya Khan',N'Cuttack',N'India','2025-02-14');

INSERT dbo.Products (product_name, category, price) VALUES
(N'Wireless Mouse',N'Accessories',799.00),
(N'Mechanical Keyboard',N'Accessories',3499.00),
(N'USB-C Hub',N'Accessories',2199.00),
(N'Laptop Stand',N'Office',1599.00),
(N'27-inch Monitor',N'Displays',18999.00),
(N'Noise Cancelling Headphones',N'Audio',8999.00),
(N'Webcam Pro',N'Video',5499.00),
(N'Portable SSD 1TB',N'Storage',7299.00),
(N'Unordered Desk Lamp',N'Office',1299.00);

/* Order dates include this year and prior years. Orders 1-6 are prior-year examples;
   the remaining orders cover multiple months, cities, statuses, and repeat customers. */
INSERT dbo.Orders (customer_id, order_date, status, total_amount) VALUES
(1,'2025-11-03',N'Delivered',4298.00), (2,'2025-12-12',N'Delivered',8999.00),
(3,'2025-12-19',N'Cancelled',799.00), (4,'2026-01-08',N'Delivered',18999.00),
(5,'2026-01-22',N'Delivered',3499.00), (6,'2026-02-04',N'Delivered',7299.00),
(1,'2026-02-16',N'Delivered',10198.00), (2,'2026-03-02',N'Delivered',2199.00),
(3,'2026-03-17',N'Shipped',8999.00), (4,'2026-04-11',N'Delivered',10998.00),
(7,'2026-04-28',N'Delivered',1599.00), (8,'2026-05-05',N'Delivered',18999.00),
(9,'2026-05-21',N'Delivered',7299.00), (10,'2026-06-09',N'Delivered',4298.00),
(11,'2026-06-23',N'Delivered',8999.00), (12,'2026-07-14',N'Delivered',5698.00),
(1,'2026-07-30',N'Delivered',18999.00), (2,'2026-08-03',N'Delivered',7299.00),
(3,'2026-08-19',N'Delivered',3499.00), (4,'2026-09-06',N'Delivered',8999.00),
(5,'2026-09-25',N'Delivered',2199.00), (6,'2026-10-02',N'Delivered',18999.00),
(7,'2026-10-13',N'Delivered',8999.00), (8,'2026-10-29',N'Returned',1599.00),
(9,'2026-11-02',N'Delivered',10998.00), (10,'2026-11-06',N'Delivered',7299.00),
(11,'2026-11-10',N'Shipped',18999.00), (12,'2026-11-14',N'Delivered',4298.00),
(1,'2026-11-18',N'Delivered',8999.00), (2,'2026-11-21',N'Processing',2199.00),
(4,'2026-11-24',N'Delivered',7299.00), (14,'2026-11-25',N'Delivered',5499.00),
(15,'2026-11-26',N'Processing',1599.00), (13,'2026-03-30',N'Delivered',8999.00),
(14,'2026-08-07',N'Delivered',3499.00), (15,'2026-09-19',N'Delivered',2199.00),
(10,'2026-10-20',N'Delivered',18999.00), (1,'2026-01-31',N'Delivered',7299.00),
(2,'2026-02-27',N'Delivered',8999.00), (3,'2026-04-03',N'Delivered',4298.00),
(4,'2026-05-16',N'Delivered',3499.00), (5,'2026-06-29',N'Delivered',8999.00),
(6,'2026-07-08',N'Delivered',2199.00), (7,'2026-08-26',N'Delivered',18999.00),
(8,'2026-09-11',N'Delivered',7299.00), (9,'2026-10-07',N'Delivered',5499.00),
(1,'2026-03-25',N'Delivered',1599.00), (2,'2026-07-02',N'Delivered',18999.00),
(4,'2026-08-12',N'Delivered',8999.00), (10,'2026-09-28',N'Delivered',2199.00);

/* Generate one or two realistic product lines per order, then derive each order total. */
INSERT dbo.Order_Items (order_id, product_id, quantity, unit_price)
SELECT o.order_id, p.product_id, (o.order_id % 3) + 1, p.price
FROM dbo.Orders AS o
JOIN dbo.Products AS p ON p.product_id = ((o.order_id - 1) % 8) + 1;

INSERT dbo.Order_Items (order_id, product_id, quantity, unit_price)
SELECT o.order_id, p.product_id, 1 + (o.order_id % 2), p.price
FROM dbo.Orders AS o
JOIN dbo.Products AS p ON p.product_id = ((o.order_id + 2) % 8) + 1
WHERE o.order_id % 3 = 0;

UPDATE o
SET total_amount = totals.order_total
FROM dbo.Orders AS o
CROSS APPLY
(
    SELECT SUM(CONVERT(DECIMAL(14,2), oi.quantity * oi.unit_price)) AS order_total
    FROM dbo.Order_Items AS oi
    WHERE oi.order_id = o.order_id
) AS totals;
GO

