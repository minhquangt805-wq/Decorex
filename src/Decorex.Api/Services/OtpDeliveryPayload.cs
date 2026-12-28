namespace Decorex.Api.Services;
internal sealed record OtpDeliveryPayload(Guid TokenId, string ProtectedCode)
{
    internal const string ProtectorPurpose = "Decorex.OtpDelivery.v1";
}

internal sealed record InvitationDeliveryPayload(Guid InvitationId, string ProtectedToken)
{
    internal const string ProtectorPurpose = "Decorex.InvitationDelivery.v1";
}
internal sealed record PasswordResetDeliveryPayload(string ProtectedToken)
{
    internal const string ProtectorPurpose = "Decorex.PasswordResetDelivery.v1";
}
