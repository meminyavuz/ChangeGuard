namespace ChangeGuard.Scripts.IntegrationTests;

public class SqlReadingTests(ScriptFixture script) : IClassFixture<ScriptFixture>
{
    [Theory]
    [InlineData("alter table IF EXISTS only Billing.Customers * drop IF EXISTS Fax cascade", "billing.customers: Delete fax")]
    [InlineData("ALTER TABLE a ALTER b SET DATA TYPE numeric(10, 2), ALTER COLUMN c TYPE int USING f(c, 1)", "a: ChangeType b", "a: ChangeType c")]
    [InlineData("ALTER TABLE a DROP COLUMN b; ALTER TABLE a DROP COLUMN c;", "a: Delete b", "a: Delete c")]
    [InlineData("ALTER TABLE a DROP COLUMN b; DROP TABLE a;", "a")]
    [InlineData("DROP TABLE IF EXISTS a, x.\"B\"\"c\" CASCADE; DROP MATERIALIZED VIEW v; ALTER VIEW w RENAME COLUMN c TO d", "a", "v", "w: Rename c", "x.B\"c")]
    [InlineData("ALTER TABLE a RENAME TO b", "a")]
    [InlineData("ALTER TABLE a SET SCHEMA b", "a")]
    [InlineData("ALTER TABLE müşteri DROP \"Şehir\"", "müşteri: Delete Şehir")]
    // As Entity Framework writes it.
    [InlineData("DO $EF$ BEGIN IF NOT EXISTS(SELECT 1 FROM h WHERE m = 'x') THEN ALTER TABLE \"A\" DROP COLUMN \"B\"; END IF; END $EF$;", "A: Delete B")]
    // Texts, comments and data are not commands, and what follows them still is.
    [InlineData("-- DROP TABLE x; it's\nDROP TABLE a", "a")]
    [InlineData("/* DROP TABLE x; /* ' */ DROP TABLE y; */ DROP TABLE a", "a")]
    [InlineData("INSERT INTO t VALUES ('it''s; DROP TABLE x', E'\\'; DROP TABLE y'); DROP TABLE a", "a")]
    [InlineData("COPY t (b) FROM stdin;\nit's DROP TABLE x;\n\\.\nDROP TABLE a", "a")]
    [InlineData("ALTER TABLE a ALTER b SET DEFAULT $$x;$$, DROP COLUMN c", "a: Delete c")]
    [InlineData("SELECT 'not closed; DROP TABLE a;", "a")]
    // These do not take a name away.
    [InlineData("ALTER TABLE a DROP CONSTRAINT b, RENAME CONSTRAINT c TO d, ALTER c SET NOT NULL, ADD CONSTRAINT e CHECK (c > 0), OWNER TO f")]
    [InlineData("DROP INDEX a; CREATE TRIGGER t BEFORE UPDATE ON a FOR EACH ROW EXECUTE FUNCTION f(); GRANT EXECUTE ON FUNCTION f() TO g")]
    public async Task Commands_are_read(string sql, params string[] changes) =>
        Assert.Equal(changes, await script.ReadChangesAsync(sql));
}
