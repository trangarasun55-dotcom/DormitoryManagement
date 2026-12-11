-- Run in phpMyAdmin/MySQL after services/start.ps1 has initialized the seed data.
SHOW DATABASES LIKE 'student_db';
SHOW DATABASES LIKE 'dormitory_db';
SHOW DATABASES LIKE 'registration_db';

SELECT 'students' AS collection_name, COUNT(*) AS record_count FROM student_db.Students;
SELECT 'accounts' AS collection_name, COUNT(*) AS record_count FROM student_db.UserAccounts;
SELECT 'buildings' AS collection_name, COUNT(*) AS record_count FROM dormitory_db.Buildings;
SELECT 'rooms' AS collection_name, COUNT(*) AS record_count FROM dormitory_db.Rooms;
SELECT 'reservations' AS collection_name, COUNT(*) AS record_count FROM dormitory_db.Reservations;
SELECT 'registrations' AS collection_name, COUNT(*) AS record_count FROM registration_db.Registrations;
SELECT 'review_history' AS collection_name, COUNT(*) AS record_count FROM registration_db.RegistrationHistory;
