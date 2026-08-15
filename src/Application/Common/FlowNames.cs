namespace Kart.Notification.Application.Common;

/// <summary>
/// Business-flow tags for KartFlowContext.Push, per kart-conventions.md's per-flow tracing/logging
/// standard. Kept as the same literal value across every service.
/// </summary>
public static class FlowNames
{
    public const string UserRegistrationLoginAuthentication = "UserRegistrationLoginAuthentication";
    public const string NormalShoppingPurchaseJourney = "NormalShoppingPurchaseJourney";
    public const string OrderManagementAdmin = "OrderManagementAdmin";
    public const string PaymentProcessingFraudCheck = "PaymentProcessingFraudCheck";
    public const string ShippingWarehouseFulfillment = "ShippingWarehouseFulfillment";
    public const string WishlistSavedItems = "WishlistSavedItems";
}
