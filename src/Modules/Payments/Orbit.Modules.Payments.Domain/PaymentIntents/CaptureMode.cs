namespace Orbit.Modules.Payments.Domain.PaymentIntents;

internal enum CaptureMode
{
    CaptureAtCheckout = 0,
    AuthThenCapture = 1,
}
