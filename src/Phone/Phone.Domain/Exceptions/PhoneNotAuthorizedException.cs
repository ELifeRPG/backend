namespace ELifeRPG.Phone.Domain.Exceptions;

/// <summary>The actor is not the phone's owner and did not supply its PIN — see <c>PhoneDevice.Unlock</c>.</summary>
public class PhoneNotAuthorizedException(string message) : Exception(message);
