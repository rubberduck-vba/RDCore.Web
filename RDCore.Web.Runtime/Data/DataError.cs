namespace RDCore.Web.Runtime.Data;

// how a database command failed: each member's value is its Err.Number.
internal enum DataError
{
    dataUnavailable = unchecked((int)0x80040000) + 4001,
    dataTimeout,
    dataCommandFailed,
    dataTooManyRows,
    dataUniqueViolation,
    dataForeignKeyViolation,
    dataConstraintViolation,
    dataConflict,
    dataInvalidValue,
}
