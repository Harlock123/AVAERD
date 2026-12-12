-- A made-up shop, for trying AVAERD and for its tests: customers, orders, products, stock and shipping.
-- It has the shapes a real schema has: composite keys (order_lines, stock), a composite foreign key
-- (shipment_items and returns point at an order line), self-references (employees.manager_id,
-- categories.parent_id), a one-to-one table (customer_profiles), optional keys (nullable foreign keys),
-- a view, and a log table whose keys were never declared (audit_log), which AVAERD's
-- "likely relationships" should find.
--
-- Comments inside a CREATE TABLE are the tables' and columns' descriptions: SQLite keeps them with the table, and
-- AVAERD shows them (a comment on the CREATE line describes the table; one at the end of a column's line, the column).
--
-- Build it with:  sqlite3 samples/shop.db < samples/shop.sql

PRAGMA foreign_keys = ON;

CREATE TABLE regions (
    region_id   INTEGER PRIMARY KEY,
    name        TEXT NOT NULL UNIQUE
);

CREATE TABLE customers ( -- People and businesses who have ordered, or signed up to.
    customer_id INTEGER PRIMARY KEY,
    name        TEXT NOT NULL,
    email       TEXT NOT NULL UNIQUE,                    -- Where receipts go; also their sign-in name.
    region_id   INTEGER REFERENCES regions (region_id),  -- Their sales region; empty until they first order.
    created_at  TEXT NOT NULL                            -- When they signed up (ISO 8601, UTC).
);

CREATE TABLE customer_profiles ( -- Optional extras about a customer, one row at most each.
    customer_id  INTEGER PRIMARY KEY REFERENCES customers (customer_id),
    loyalty_tier TEXT NOT NULL DEFAULT 'bronze',  -- bronze, silver or gold, from the last year's spend.
    birthday     TEXT,
    marketing_ok INTEGER NOT NULL DEFAULT 0
);

CREATE TABLE addresses (
    address_id  INTEGER PRIMARY KEY,
    customer_id INTEGER NOT NULL REFERENCES customers (customer_id),
    kind        TEXT NOT NULL,
    line1       TEXT NOT NULL,
    line2       TEXT,
    city        TEXT NOT NULL,
    postcode    TEXT NOT NULL
);

CREATE TABLE employees (
    employee_id INTEGER PRIMARY KEY,
    name        TEXT NOT NULL,
    title       TEXT NOT NULL,
    manager_id  INTEGER REFERENCES employees (employee_id),
    region_id   INTEGER NOT NULL REFERENCES regions (region_id)
);

CREATE TABLE suppliers (
    supplier_id INTEGER PRIMARY KEY,
    name        TEXT NOT NULL,
    region_id   INTEGER REFERENCES regions (region_id),
    phone       TEXT
);

CREATE TABLE categories (
    category_id INTEGER PRIMARY KEY,
    name        TEXT NOT NULL,
    parent_id   INTEGER REFERENCES categories (category_id)
);

CREATE TABLE products ( -- Everything the shop sells.
    product_id  INTEGER PRIMARY KEY,
    sku         TEXT NOT NULL UNIQUE,  -- Stock-keeping unit, printed on the shelf label.
    name        TEXT NOT NULL,
    category_id INTEGER NOT NULL REFERENCES categories (category_id),
    supplier_id INTEGER NOT NULL REFERENCES suppliers (supplier_id),
    price       NUMERIC(10, 2) NOT NULL  -- Today's price, before tax; order lines keep the price paid.
);

CREATE TABLE warehouses (
    warehouse_id INTEGER PRIMARY KEY,
    name         TEXT NOT NULL,
    region_id    INTEGER NOT NULL REFERENCES regions (region_id)
);

CREATE TABLE stock ( -- How many of each product each warehouse holds.
    warehouse_id INTEGER NOT NULL REFERENCES warehouses (warehouse_id),
    product_id   INTEGER NOT NULL REFERENCES products (product_id),
    on_hand      INTEGER NOT NULL DEFAULT 0,
    reorder_at   INTEGER NOT NULL DEFAULT 10,  -- Reorder from the supplier when on_hand falls to this.
    PRIMARY KEY (warehouse_id, product_id)
);

CREATE TABLE orders ( -- One row per checkout; its lines are in order_lines.
    order_id        INTEGER PRIMARY KEY,
    customer_id     INTEGER NOT NULL REFERENCES customers (customer_id),
    employee_id     INTEGER REFERENCES employees (employee_id),       -- Who took a phone order; empty for web orders.
    ship_address_id INTEGER REFERENCES addresses (address_id),        -- Empty for orders collected in person.
    ordered_at      TEXT NOT NULL,
    status          TEXT NOT NULL                                     -- new, paid, shipped, delivered or cancelled.
);

CREATE TABLE order_lines ( -- What was ordered: a product, how many, and the price paid.
    order_id   INTEGER NOT NULL REFERENCES orders (order_id),
    line_no    INTEGER NOT NULL,                                 -- 1, 2, 3… within the order.
    product_id INTEGER NOT NULL REFERENCES products (product_id),
    quantity   INTEGER NOT NULL,
    unit_price NUMERIC(10, 2) NOT NULL,                          -- The price when ordered, which products.price may since have changed.
    PRIMARY KEY (order_id, line_no)
);

CREATE TABLE shipments (
    shipment_id  INTEGER PRIMARY KEY,
    order_id     INTEGER NOT NULL REFERENCES orders (order_id),
    warehouse_id INTEGER NOT NULL REFERENCES warehouses (warehouse_id),
    carrier      TEXT,
    shipped_at   TEXT
);

CREATE TABLE shipment_items (
    shipment_id INTEGER NOT NULL REFERENCES shipments (shipment_id),
    order_id    INTEGER NOT NULL,
    line_no     INTEGER NOT NULL,
    quantity    INTEGER NOT NULL,
    PRIMARY KEY (shipment_id, order_id, line_no),
    FOREIGN KEY (order_id, line_no) REFERENCES order_lines (order_id, line_no)
);

CREATE TABLE payments (
    payment_id INTEGER PRIMARY KEY,
    order_id   INTEGER NOT NULL REFERENCES orders (order_id),
    amount     NUMERIC(10, 2) NOT NULL,
    method     TEXT NOT NULL,
    paid_at    TEXT NOT NULL
);

CREATE TABLE returns (
    return_id   INTEGER PRIMARY KEY,
    order_id    INTEGER NOT NULL,
    line_no     INTEGER NOT NULL,
    reason      TEXT,
    received_at TEXT,
    FOREIGN KEY (order_id, line_no) REFERENCES order_lines (order_id, line_no)
);

-- Written by an old batch job: its keys were never declared.
CREATE TABLE audit_log ( -- Who did what to which order; written by the nightly batch job.
    audit_id    INTEGER PRIMARY KEY,
    customer_id INTEGER,
    order_id    INTEGER,
    happened_at TEXT NOT NULL,
    note        TEXT
);

-- A table with no primary key, as legacy databases often have.
CREATE TABLE import_staging (
    raw_line    TEXT,
    imported_at TEXT
);

-- Indexes. SQLite doesn't index foreign keys by itself: these cover the busiest ones, and the health check
-- (Database › Check Schema Health) lists the rest. ix_products_sku repeats the index UNIQUE already made.
CREATE INDEX ix_orders_customer ON orders (customer_id);
CREATE INDEX ix_order_lines_product ON order_lines (product_id);
CREATE INDEX ix_addresses_customer ON addresses (customer_id);
CREATE INDEX ix_payments_order ON payments (order_id);
CREATE INDEX ix_products_sku ON products (sku);

CREATE VIEW order_totals AS
SELECT o.order_id, o.customer_id, SUM(l.quantity * l.unit_price) AS total
FROM orders o JOIN order_lines l ON l.order_id = o.order_id
GROUP BY o.order_id, o.customer_id;

INSERT INTO regions (region_id, name) VALUES (1, 'North'), (2, 'South');
INSERT INTO customers VALUES (1, 'Ada Byrne', 'ada@example.com', 1, '2026-01-04'),
                             (2, 'Tomas Reyes', 'tomas@example.com', 2, '2026-02-11');
INSERT INTO categories VALUES (1, 'Tools', NULL), (2, 'Hand tools', 1);
INSERT INTO suppliers VALUES (1, 'Acme Forge', 1, NULL);
INSERT INTO products VALUES (1, 'HT-001', 'Claw hammer', 2, 1, 14.50);
INSERT INTO orders VALUES (1, 1, NULL, NULL, '2026-03-01', 'shipped');
INSERT INTO order_lines VALUES (1, 1, 1, 2, 14.50);

-- Statistics, which is where AVAERD's row counts come from (it never counts rows). These are a busy shop's, not
-- the handful of rows above, so the diagram has something to show: ANALYZE makes the table, then it's filled in.
ANALYZE;
DELETE FROM sqlite_stat1;
INSERT INTO sqlite_stat1 (tbl, idx, stat) VALUES
    ('regions', NULL, '6'), ('customers', NULL, '48210'), ('customer_profiles', NULL, '12940'),
    ('addresses', NULL, '61377'), ('employees', NULL, '84'), ('suppliers', NULL, '212'), ('categories', NULL, '96'),
    ('products', NULL, '3841'), ('warehouses', NULL, '5'), ('stock', NULL, '17450'), ('orders', NULL, '391520'),
    ('order_lines', NULL, '1204388'), ('shipments', NULL, '377109'), ('shipment_items', NULL, '1150233'),
    ('payments', NULL, '402115'), ('returns', NULL, '8820'), ('audit_log', NULL, '2730114'), ('import_staging', NULL, '0');
