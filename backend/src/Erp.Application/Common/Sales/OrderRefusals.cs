namespace Erp.Application.Common.Sales;

/// <summary>
/// The refusals an order edit or delete can meet, as the person sees them.
///
/// They are Arabic sentences, not English ones: the interface shows the detail of a refused request as it
/// arrives, so a sentence written for a log would land on the screen untranslated. Each one also carries a
/// stable code, so the interface can translate the refusal itself when it has a translation for it, and the
/// code is what a test asserts on rather than matching Arabic text.
/// </summary>
public static class OrderRefusals
{
    /// <summary>409: the order has left draft, so its contents are no longer the editable part of its story.</summary>
    public const string NotEditableCode = "order_not_editable";

    public const string NotEditable =
        "لا يمكن تعديل الطلب بعد تأكيده. استخدم الإلغاء أو الإرجاع بدلًا من التعديل.";

    /// <summary>409: deleting an order that left draft would erase a sale that stock and money already moved for.</summary>
    public const string NotDeletableCode = "order_not_deletable";

    public const string NotDeletable =
        "لا يمكن حذف الطلب بعد تأكيده. استخدم الإلغاء بدلًا من الحذف.";

    /// <summary>403: someone else's order, and the caller is not a manager over it.</summary>
    public const string NotOwnedCode = "order_not_owned";

    public const string NotOwned =
        "لا يمكنك تعديل طلب لا يخصك. مدير الفرع أو المسؤول فقط يمكنه تعديله.";

    /// <summary>403: a manager reaching past their own branch.</summary>
    public const string OutOfBranchCode = "order_out_of_branch";

    public const string OutOfBranch =
        "هذا الطلب تابع لفرع آخر، ولا يمكنك تعديله.";

    /// <summary>409: stock already left the warehouse for this order, so deleting it would orphan the movement.</summary>
    public const string StockIssuedCode = "order_delete_stock_issued";

    public const string StockIssued =
        "لا يمكن حذف الطلب لأن المخزون صُرف بالفعل. استخدم الإلغاء بدلًا من الحذف.";

    /// <summary>409: money is recorded against this order; deleting it would leave the payment without a sale.</summary>
    public const string PaymentsRecordedCode = "order_delete_payments_recorded";

    public const string PaymentsRecorded =
        "لا يمكن حذف الطلب لأن عليه مدفوعات مسجّلة. استخدم الإلغاء بدلًا من الحذف.";

    /// <summary>403: an unauthenticated caller reached an operation that needs an actor.</summary>
    public const string NoActorCode = "order_no_actor";

    public const string NoActor = "لازم تسجيل الدخول الأول.";
}
