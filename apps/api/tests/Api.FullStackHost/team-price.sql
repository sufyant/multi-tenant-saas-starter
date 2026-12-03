-- The seeded plans cost nothing, and a free plan has no checkout (billing.plan_free), so Team gets the prices that a product's system
-- admin would give it: 12.00 a person a month, 120.00 a year. Database.cs runs this after the migrations and before either host starts,
-- so no cache holds the plan yet and no cache tag needs to go (the rule of BulkWriteTests is for a write while the hosts run).
UPDATE control_plane.plans SET per_person_monthly = 1200, per_person_yearly = 12000 WHERE name = 'Team';
