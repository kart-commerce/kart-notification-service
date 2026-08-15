namespace Kart.Notification.Application.Common;

/// <summary>
/// Business-flow tags for KartFlowContext.Push, per kart-conventions.md's per-flow tracing/logging
/// standard. Kept as the same literal value across every service. This service is a pure fan-in
/// consumer (business-flows.md flow #10, "Notifications") of every other flow's own events, so per
/// checkpoint-logging-standard.md its own Flow tag per consumed message reflects the ORIGINATING
/// flow where determinable — reusing the exact literal each producing service already tags that
/// event with (see e.g. kart-order-service's/kart-payment-service's own ShoppingJourneyEventTypes
/// splits) — rather than a generic flow of its own. `ShippingWarehouseFulfillment` and
/// `WishlistSavedItems` have no upstream precedent to reuse yet (kart-shipping-service,
/// kart-delivery-tracking-service, kart-wishlist-service are all "Not started" per that standard's
/// rollout table) — derived directly from business-flows.md flows #8 and #13's own titles, same
/// concatenation convention as every other entry here.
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
