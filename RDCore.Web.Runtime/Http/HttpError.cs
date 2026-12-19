namespace RDCore.Web.Runtime.Http;

// RDWeb's enumeration HttpError (Symbols/RDWeb.json): the errors a call of HttpClient.Send raises when the exchange fails, with WinHTTP's numbers. A status
// the server answers is data, never one of these. Each has its description in RDWebHttpResources, English and French.
internal enum HttpError
{
    httpTimeout = unchecked((int)0x80072EE2),
    httpNameNotResolved = unchecked((int)0x80072EE7),
    httpCannotConnect = unchecked((int)0x80072EFD),
    httpConnectionDropped = unchecked((int)0x80072EFE),
    httpInvalidResponse = unchecked((int)0x80072F78),
    httpSecureFailure = unchecked((int)0x80072F8F),
    httpResponseTooLarge = unchecked((int)0x80072F98),
}
