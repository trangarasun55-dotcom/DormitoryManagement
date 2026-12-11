-- Optional one-time setup for a local MySQL 8 / MariaDB instance.
-- Run as a database administrator after replacing the sample password.
-- Services create their own tables and seed empty tables on startup.

CREATE DATABASE IF NOT EXISTS student_db CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;
CREATE DATABASE IF NOT EXISTS dormitory_db CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;
CREATE DATABASE IF NOT EXISTS registration_db CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;

CREATE USER IF NOT EXISTS 'dormitory_app'@'localhost' IDENTIFIED BY 'CHANGE_THIS_PASSWORD';
CREATE USER IF NOT EXISTS 'dormitory_app'@'127.0.0.1' IDENTIFIED BY 'CHANGE_THIS_PASSWORD';
GRANT SELECT, INSERT, UPDATE, DELETE, CREATE ON student_db.* TO 'dormitory_app'@'localhost';
GRANT SELECT, INSERT, UPDATE, DELETE, CREATE ON dormitory_db.* TO 'dormitory_app'@'localhost';
GRANT SELECT, INSERT, UPDATE, DELETE, CREATE ON registration_db.* TO 'dormitory_app'@'localhost';
GRANT SELECT, INSERT, UPDATE, DELETE, CREATE ON student_db.* TO 'dormitory_app'@'127.0.0.1';
GRANT SELECT, INSERT, UPDATE, DELETE, CREATE ON dormitory_db.* TO 'dormitory_app'@'127.0.0.1';
GRANT SELECT, INSERT, UPDATE, DELETE, CREATE ON registration_db.* TO 'dormitory_app'@'127.0.0.1';
FLUSH PRIVILEGES;
