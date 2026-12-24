using System.Globalization;
using System.Resources;

namespace RDCore.Web;

// the strings of RDWebResources.resx, in the language of the user interface (RDWebResources.fr.resx for French).
internal static class RDWebResources
{
    private static readonly ResourceManager Strings = new("RDCore.Web.RDWebResources", typeof(RDWebResources).Assembly);

    private static string Get(string name) => Strings.GetString(name, CultureInfo.CurrentUICulture) ?? name;

    public static string Endpoint_InvalidRoute => Get(nameof(Endpoint_InvalidRoute));
    public static string Endpoint_RouteParameterIsNoParameter => Get(nameof(Endpoint_RouteParameterIsNoParameter));
    public static string Pool_InvalidSize => Get(nameof(Pool_InvalidSize));
    public static string Pool_InvalidLimit => Get(nameof(Pool_InvalidLimit));
    public static string KeptMachines_InvalidLimit => Get(nameof(KeptMachines_InvalidLimit));
    public static string Endpoint_KeptMachineKeyIsNoRouteParameter => Get(nameof(Endpoint_KeptMachineKeyIsNoRouteParameter));
    public static string Endpoint_NewMachineIsNotKept => Get(nameof(Endpoint_NewMachineIsNotKept));
    public static string Startup_RunFailed => Get(nameof(Startup_RunFailed));
    public static string Startup_RecordedUnreadable => Get(nameof(Startup_RecordedUnreadable));
    public static string Startup_NoFunction => Get(nameof(Startup_NoFunction));
    public static string Startup_NonObjectParameter => Get(nameof(Startup_NonObjectParameter));
    public static string Startup_NoService => Get(nameof(Startup_NoService));
    public static string Startup_ServiceCycle => Get(nameof(Startup_ServiceCycle));
    public static string Startup_SingletonTakesShorterLived => Get(nameof(Startup_SingletonTakesShorterLived));
    public static string Problem_ResponseUnreadable => Get(nameof(Problem_ResponseUnreadable));
    public static string Hosting_NoKeptMachines => Get(nameof(Hosting_NoKeptMachines));
    public static string Problem_NoMachine => Get(nameof(Problem_NoMachine));
    public static string Problem_MachineAlreadyMade => Get(nameof(Problem_MachineAlreadyMade));
    public static string Problem_MachinesFull => Get(nameof(Problem_MachinesFull));
    public static string Pool_NoMachineInTime => Get(nameof(Pool_NoMachineInTime));
    public static string Pool_MachineDidNotStop => Get(nameof(Pool_MachineDidNotStop));
    public static string Pool_MachineNotMade => Get(nameof(Pool_MachineNotMade));
    public static string Endpoint_BodyIsNoParameter => Get(nameof(Endpoint_BodyIsNoParameter));
    public static string Endpoint_BodyIsRouteParameter => Get(nameof(Endpoint_BodyIsRouteParameter));
    public static string Request_BodyIsNotJson => Get(nameof(Request_BodyIsNotJson));
    public static string Request_BodyMustBeJson => Get(nameof(Request_BodyMustBeJson));
    public static string Problem_RuntimeError => Get(nameof(Problem_RuntimeError));
    public static string Problem_NotFound => Get(nameof(Problem_NotFound));
    public static string Problem_Refused => Get(nameof(Problem_Refused));
    public static string Problem_DidNotComplete => Get(nameof(Problem_DidNotComplete));
    public static string ImplicitBodyBinding_Message => Get(nameof(ImplicitBodyBinding_Message));
    public static string ImplicitBodyBinding_Fix => Get(nameof(ImplicitBodyBinding_Fix));
    public static string SeveralBodyParameters_Message => Get(nameof(SeveralBodyParameters_Message));
    public static string MemberNotRoundTripped_Message => Get(nameof(MemberNotRoundTripped_Message));
    public static string MemberNotRoundTripped_ReadOnly => Get(nameof(MemberNotRoundTripped_ReadOnly));
    public static string MemberNotRoundTripped_Dictionary => Get(nameof(MemberNotRoundTripped_Dictionary));
    public static string Service_NotAClass => Get(nameof(Service_NotAClass));
    public static string Service_UnknownLifetime => Get(nameof(Service_UnknownLifetime));
    public static string Service_NotItsType => Get(nameof(Service_NotItsType));
    public static string Service_DuplicateName => Get(nameof(Service_DuplicateName));
    public static string NonObjectFactoryParameter_Message => Get(nameof(NonObjectFactoryParameter_Message));
    public static string StatusCodeOutOfRange_Message => Get(nameof(StatusCodeOutOfRange_Message));
    public static string MalformedKeptMachineKey_Message => Get(nameof(MalformedKeptMachineKey_Message));
    public static string MalformedKeptMachineKey_NamesAnnotation => Get(nameof(MalformedKeptMachineKey_NamesAnnotation));
    public static string IllegalAuthorize_PolicyLeftOut => Get(nameof(IllegalAuthorize_PolicyLeftOut));
    public static string IllegalAuthorize_MalformedName => Get(nameof(IllegalAuthorize_MalformedName));
    public static string IllegalAuthorize_ProtectsNothing => Get(nameof(IllegalAuthorize_ProtectsNothing));
    public static string IllegalAuthorize_Named => Get(nameof(IllegalAuthorize_Named));
    public static string OpenApi_Value => Get(nameof(OpenApi_Value));
    public static string OpenApi_Completed => Get(nameof(OpenApi_Completed));
    public static string OpenApi_Ended => Get(nameof(OpenApi_Ended));
    public static string OpenApi_Result => Get(nameof(OpenApi_Result));
    public static string OpenApi_RuntimeError => Get(nameof(OpenApi_RuntimeError));
    public static string OpenApi_Unavailable => Get(nameof(OpenApi_Unavailable));
    public static string OpenApi_NoMachine => Get(nameof(OpenApi_NoMachine));
    public static string OpenApi_MachineAlreadyMade => Get(nameof(OpenApi_MachineAlreadyMade));
    public static string Authentication_KindUnknown => Get(nameof(Authentication_KindUnknown));
    public static string Authentication_KindNotServed => Get(nameof(Authentication_KindNotServed));
    public static string Authentication_AuthorityNotHttps => Get(nameof(Authentication_AuthorityNotHttps));
    public static string Authentication_KeyMissing => Get(nameof(Authentication_KeyMissing));
    public static string Startup_SchemeNotDeclared => Get(nameof(Startup_SchemeNotDeclared));
    public static string Startup_SchemeOfAnotherKind => Get(nameof(Startup_SchemeOfAnotherKind));
    public static string Startup_SchemeNotNamed => Get(nameof(Startup_SchemeNotNamed));
    public static string Startup_NoDefaultScheme => Get(nameof(Startup_NoDefaultScheme));
    public static string Startup_PolicyNotAdded => Get(nameof(Startup_PolicyNotAdded));
    public static string Startup_PolicySchemeNotNamed => Get(nameof(Startup_PolicySchemeNotNamed));
    public static string Hosting_KnownProxyInvalid => Get(nameof(Hosting_KnownProxyInvalid));
    public static string Startup_AnnotationArguments => Get(nameof(Startup_AnnotationArguments));
    public static string Startup_AnnotationNotRead => Get(nameof(Startup_AnnotationNotRead));
    public static string Startup_IllegalAuthorize => Get(nameof(Startup_IllegalAuthorize));
    public static string Annotation_ArgumentMissing => Get(nameof(Annotation_ArgumentMissing));
    public static string Annotation_ArgumentOfWrongKind => Get(nameof(Annotation_ArgumentOfWrongKind));
    public static string Annotation_LeftoverText => Get(nameof(Annotation_LeftoverText));
}
