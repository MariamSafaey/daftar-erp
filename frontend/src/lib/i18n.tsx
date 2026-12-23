import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react'

export type Lang = 'ar' | 'en'

/** [Arabic, English] — Arabic is the first language of the product. */
const dict = {
  /* ---------- shell ---------- */
  'app.name': ['دفتر', 'Daftar'],
  'app.tagline': ['نظام إدارة المؤسسة', 'Enterprise operations'],
  'nav.group.operations': ['العمل اليومي', 'Operations'],
  'nav.group.governance': ['الحوكمة', 'Governance'],
  'nav.group.admin': ['الإدارة', 'Administration'],
  'nav.dashboard': ['لوحة التحكم', 'Overview'],
  'nav.orders': ['الأوردرات', 'Orders'],
  'nav.customers': ['العملاء', 'Customers'],
  'nav.catalogue': ['الكتالوج', 'Catalogue'],
  'nav.stock': ['المخزون', 'Inventory'],
  'nav.approvals': ['الموافقات', 'Approvals'],
  'nav.audit': ['سجل التدقيق', 'Audit trail'],
  'nav.reports': ['التقارير', 'Reports'],
  'nav.org': ['الفروع والمخازن', 'Branches & warehouses'],
  'nav.employees': ['الموظفون', 'Employees'],
  'nav.users': ['المستخدمون', 'Users'],
  'nav.roles': ['الأدوار والصلاحيات', 'Roles & permissions'],
  'nav.ceilings': ['سقوف الموافقة', 'Approval ceilings'],
  'nav.signout': ['خروج', 'Sign out'],
  'nav.notifications': ['الإشعارات', 'Notifications'],
  'nav.language': ['اللغة', 'Language'],

  /* ---------- common ---------- */
  'common.search': ['بحث', 'Search'],
  'common.filter': ['تصفية', 'Filter'],
  'common.all': ['الكل', 'All'],
  'common.save': ['حفظ', 'Save'],
  'common.cancel': ['إلغاء', 'Cancel'],
  'common.clearSearch': ['امسح البحث', 'Clear search'],
  'common.close': ['إغلاق', 'Close'],
  'common.confirm': ['تأكيد', 'Confirm'],
  'common.create': ['إضافة', 'New'],
  'common.edit': ['تعديل', 'Edit'],
  'common.delete': ['حذف', 'Delete'],
  'common.retry': ['إعادة المحاولة', 'Retry'],
  'common.loading': ['جارٍ التحميل…', 'Loading…'],
  'common.saving': ['جارٍ الحفظ…', 'Saving…'],
  'common.none': ['—', '—'],
  'common.total': ['الإجمالي', 'Total'],
  'common.actions': ['إجراءات', 'Actions'],
  'common.status': ['الحالة', 'Status'],
  'common.date': ['التاريخ', 'Date'],
  'common.amount': ['المبلغ', 'Amount'],
  'common.notes': ['ملاحظات', 'Notes'],
  'common.reason': ['السبب', 'Reason'],
  'common.reference': ['المرجع', 'Reference'],
  'common.quantity': ['الكمية', 'Quantity'],
  'common.product': ['الصنف', 'Product'],
  'common.warehouse': ['المخزن', 'Warehouse'],
  'common.branch': ['الفرع', 'Branch'],
  'common.category': ['التصنيف', 'Category'],
  'common.price': ['السعر', 'Price'],
  'common.cost': ['التكلفة', 'Cost'],
  'common.active': ['مفعّل', 'Active'],
  'common.inactive': ['موقوف', 'Inactive'],
  'common.yes': ['نعم', 'Yes'],
  'common.no': ['لا', 'No'],
  'common.showing': ['{{from}} إلى {{to}} من {{total}}', '{{from}}–{{to}} of {{total}}'],
  'common.empty.title': ['لا يوجد شيء هنا بعد', 'Nothing here yet'],
  'common.empty.body': ['جرّب تغيير البحث أو التصفية.', 'Try a different search or filter.'],
  'common.error.title': ['تعذّر تحميل البيانات', 'Could not load this data'],
  'common.error.denied': ['لا تملك صلاحية هذه الشاشة', 'Not available to your account'],
  'common.error.forbidden': ['هذه الشاشة تحتاج صلاحية لا يملكها حسابك.', 'This screen needs a permission your account does not hold.'],
  'common.error.session': ['انتهت الجلستك. سجّل الدخول من جديد.', 'Your session ended. Sign in again.'],
  'common.error.body': ['الـAPI لم يرد. تأكد أنه يعمل ثم أعد المحاولة.', 'The API did not answer. Check that it is running, then retry.'],
  'common.permission': ['لا تملك صلاحية لهذا الإجراء', 'You do not have permission for this action'],
  'common.saved': ['تم الحفظ', 'Saved'],
  'common.required': ['مطلوب', 'Required'],
  'common.page': ['صفحة', 'Page'],
  'common.prev': ['السابق', 'Previous'],
  'common.next': ['التالي', 'Next'],
  'common.today': ['اليوم', 'Today'],
  'common.rows': ['صفوف', 'rows'],

  /* ---------- auth ---------- */
  'auth.statement.1': ['كل حركة في مستودعاتك،', 'Every movement in your warehouses,'],
  'auth.statement.2': ['مسجّلة، ومحسوبة، وموقّعة.', 'recorded, counted, and signed off.'],
  'auth.statement.body': [
    'مخزون، أوردرات، مدفوعات، وموافقات — في مكان واحد، وبسجل تدقيق لا يُعدّل.',
    'Stock, orders, payments and approvals in one place, with an audit trail that cannot be edited.',
  ],
  'auth.signin.title': ['تسجيل الدخول', 'Sign in'],
  'auth.signin.sub': ['استخدم بيانات حساب العمل للدخول إلى دفتر.', 'Use your work account to enter Daftar.'],
  'auth.email': ['البريد الإلكتروني', 'Email'],
  'auth.password': ['كلمة المرور', 'Password'],
  'auth.submit': ['دخول', 'Sign in'],
  'auth.submitting': ['جارٍ الدخول…', 'Signing in…'],
  'auth.reset.by.admin': [
    'كلمة المرور المنسية يعيد تعيينها مسؤول النظام.',
    'A forgotten password is reset by an administrator.',
  ],
  'auth.back': ['رجوع للدخول', 'Back to sign in'],
  'auth.demo': ['حساب تجربة · مراجعة للقراءة فقط', 'Demo account · read only'],
  'auth.demo.fill': ['تعبئة', 'fill'],
  'auth.error.credentials': ['البريد أو كلمة المرور غير صحيحة.', 'Email or password is incorrect.'],
  'auth.error.locked': ['الحساب مقفول مؤقتًا بعد محاولات فاشلة.', 'The account is locked after failed attempts.'],
  'auth.foot': ['دخول آمن · جلسة 15 دقيقة · تجديد تلقائي', 'Secure session · 15-minute token · auto-renewed'],

  /* ---------- dashboard ---------- */
  'dash.greet.morning': ['صباح الخير', 'Good morning'],
  'dash.greet.afternoon': ['مساء الخير', 'Good afternoon'],
  'dash.greet.evening': ['مساء الخير', 'Good evening'],
  'dash.sub': ['هذا ما يجري في المؤسسة الآن.', 'Here is where the business stands right now.'],
  'dash.kpi.revenue': ['الإيراد المحقّق', 'Revenue'],
  'dash.kpi.orders': ['أوردرات الفترة', 'Orders'],
  'dash.kpi.aov': ['متوسط الأوردر المحجوز', 'Average reserved order'],
  'dash.kpi.invoiced': ['المحجوز', 'Reserved'],
  'dash.kpi.collected': ['المحصّل', 'Collected'],
  'dash.kpi.collected.sub': ['نقد دخل الخزنة', 'Money actually received'],
  'dash.kpi.invoiced.sub': ['أوردرات خرجت من المسوّدة', 'Orders past draft'],
  'dash.kpi.stockvalue': ['قيمة المخزون بالتكلفة', 'Stock at cost'],
  'dash.kpi.pending': ['طلبات موافقة معلّقة', 'Pending approvals'],
  'dash.kpi.lowstock': ['أصناف تحت حد الطلب', 'Below reorder level'],
  'dash.kpi.vs': ['مقارنة بالـ30 يوم السابقة', 'vs. previous 30 days'],
  'dash.kpi.skus': ['{{n}} صنف في {{w}} مخزن', '{{n}} products across {{w}} warehouses'],
  'dash.bybranch': ['الإيراد حسب الفرع', 'Revenue by branch'],
  'dash.bybranch.sub': ['آخر 30 يومًا', 'Last 30 days'],
  'dash.lowstock': ['تحت حد الطلب', 'Below reorder level'],
  'dash.lowstock.sub': ['أصناف وصلت لحد إعادة الطلب', 'Lines at or under their reorder level'],
  'dash.recent': ['أحدث الأوردرات', 'Recent orders'],
  'dash.recent.sub': ['آخر ما تم تسجيله', 'The latest activity on the book'],
  'dash.approvals': ['بانتظار قرار', 'Awaiting a decision'],
  'dash.approvals.sub': ['طلبات لا تُنفّذ قبل الموافقة', 'Requests held until they are decided'],
  'dash.activity': ['آخر الحركات', 'Latest movements'],
  'dash.stock': ['صحة المخزون', 'Stock health'],
  'dash.empty.branch': ['لا توجد مبيعات في الفترة', 'No sales in this period'],
  'dash.empty.orders': ['لسه مفيش أوردرات مسجّلة', 'No orders recorded yet'],
  'dash.empty.approvals': ['مفيش طلبات معلّقة', 'Nothing waiting'],
  'dash.empty.lowstock': ['كل الأصناف فوق حد الطلب', 'Every line is above its reorder level'],
  'dash.viewall': ['عرض الكل', 'View all'],
  'dash.period.30': ['آخر 30 يومًا', 'Last 30 days'],
  'dash.period.7': ['آخر 7 أيام', 'Last 7 days'],
  'dash.period.today': ['اليوم', 'Today'],
  'dash.units': ['وحدة', 'units'],
  'dash.sku': ['صنف', 'SKUs'],

  /* ---------- catalogue ---------- */
  'cat.title': ['الكتالوج', 'Catalogue'],
  'cat.sub': ['الأصناف وتصنيفاتها وأسعارها. الكميات هنا مجموع كل المخازن.', 'Products, categories and prices. Quantities are summed across warehouses.'],
  'cat.tab.products': ['الأصناف', 'Products'],
  'cat.tab.categories': ['التصنيفات', 'Categories'],
  'cat.sku': ['كود الصنف', 'SKU'],
  'cat.name': ['الاسم', 'Name'],
  'cat.search': ['ابحث بالاسم أو الكود', 'Search by name or SKU'],
  'cat.new': ['صنف جديد', 'New product'],
  'cat.newCategory': ['تصنيف جديد', 'New category'],
  'cat.edit': ['تعديل الصنف', 'Edit product'],
  'cat.description': ['الوصف', 'Description'],
  'cat.reorder': ['حد الطلب', 'Reorder level'],
  'cat.stock': ['المخزون', 'In stock'],
  'cat.products': ['صنف', 'products'],
  'cat.form.new.sub': ['أضف صنفًا إلى الكتالوج. الكود لا يتكرر.', 'Add a product. The SKU must be unique.'],
  'cat.form.edit.sub': ['عدّل بيانات الصنف. الكود ثابت.', 'Edit the product. The SKU is fixed.'],
  'cat.category': ['التصنيف', 'Category'],
  'cat.parent': ['التصنيف الأب', 'Parent category'],
  'cat.noParent': ['بدون', 'None'],
  'cat.created': ['تمت إضافة الصنف', 'Product added'],
  'cat.updated': ['تم تعديل الصنف', 'Product updated'],
  'cat.category.created': ['تمت إضافة التصنيف', 'Category added'],
  'cat.stock.title': ['المخزون حسب المخزن', 'Stock by warehouse'],
  'cat.stock.empty': ['لا يوجد رصيد مسجّل لهذا الصنف', 'No stock recorded for this product'],

  /* ---------- stock ---------- */
  'stock.title': ['المخزون', 'Inventory'],
  'stock.sub': ['الأرصدة في كل مخزن، وكل حركة أثّرت عليها.', 'Balances per warehouse, and every movement that changed them.'],
  'stock.tab.levels': ['الأرصدة', 'Levels'],
  'stock.tab.movements': ['الحركات', 'Movements'],
  'stock.adjust': ['تسوية مخزون', 'Adjust stock'],
  'stock.transfer': ['تحويل بين المخازن', 'Transfer'],
  'stock.lowOnly': ['تحت حد الطلب فقط', 'Below reorder only'],
  'stock.healthy': ['طبيعي', 'Healthy'],
  'stock.detail': ['تفاصيل الرصيد', 'Stock detail'],
  'stock.detail.sub': ['الرصيد في هذا المخزن وحد الطلب الخاص به.', 'This warehouse balance and its reorder level.'],
  'stock.adjust.title': ['تسوية مخزون', 'Stock adjustment'],
  'stock.adjust.sub': ['الكمية بالسالب للنقص والموجب للزيادة. فوق حد الموافقة يتحوّل الطلب للمراجعة.', 'Negative to reduce, positive to add. Above the threshold it goes to approval.'],
  'stock.type': ['نوع الحركة', 'Movement type'],
  'stock.quantity': ['الكمية', 'Quantity'],
  'stock.quantity.hint': ['مثال: -25 أو 15', 'e.g. -25 or 15'],
  'stock.reference': ['المرجع', 'Reference'],
  'stock.notes': ['ملاحظات', 'Notes'],
  'stock.applied': ['تم تنفيذ التسوية', 'Adjustment applied'],
  'stock.queued': ['الطلب فوق الحد — اتحوّل للموافقات ولم يتحرك المخزون', 'Above the threshold — queued for approval, stock unchanged'],
  'stock.transfer.title': ['تحويل بين المخازن', 'Warehouse transfer'],
  'stock.transfer.sub': ['حركتان في معاملة واحدة: صرف من المخزن المصدر واستلام في الوجهة.', 'Two movements in one transaction: out of the source, into the destination.'],
  'stock.from': ['من مخزن', 'From'],
  'stock.to': ['إلى مخزن', 'To'],
  'stock.transferred': ['تم التحويل', 'Transfer complete'],
  'stock.movement.type': ['الحركة', 'Movement'],
  'stock.movement.when': ['التاريخ', 'When'],
  'stock.movement.by': ['المرجع', 'Reference'],
  'stock.threshold': ['حد الموافقة', 'Approval threshold'],
  'stock.threshold.note': ['التسويات أكبر من {{n}} قطعة تحتاج موافقة.', 'Adjustments larger than {{n}} units need approval.'],

  /* ---------- orders ---------- */
  'ord.raisedBy': ['أنشأه', 'Raised by'],
  'ord.title': ['الأوردرات', 'Orders'],
  'ord.sub': ['من المسوّدة إلى الاستلام: كل خطوة مسجّلة، والمخزون يتغيّر معها.', 'From draft to completion. Every step is recorded, and stock moves with it.'],
  'ord.number': ['رقم الأوردر', 'Order'],
  'ord.customer': ['العميل', 'Customer'],
  'ord.items': ['الأصناف', 'Items'],
  'ord.status': ['الحالة', 'Status'],
  'ord.payment': ['الدفع', 'Payment'],
  'ord.total': ['الإجمالي', 'Total'],
  'ord.lineTotal': ['الإجمالي', 'Line total'],
  'ord.paid': ['المدفوع', 'Paid'],
  'ord.remaining': ['المتبقي', 'Balance'],
  'ord.subtotal': ['الإجمالي قبل الخصم', 'Subtotal'],
  'ord.discount': ['الخصم', 'Discount'],
  'ord.tax': ['الضريبة', 'Tax'],
  'ord.edit': ['تعديل الطلب', 'Edit order'],
  'ord.edit.sub': ['التعديل متاح للمسودة فقط، والحفظ يستبدل محتوى الطلب بما يظهر هنا.', 'Only a draft can be edited; saving replaces the order with what the form shows.'],
  'ord.saved': ['تم حفظ التعديل', 'Order updated'],
  'ord.deleted': ['تم حذف الطلب', 'Order deleted'],
  'ord.delete': ['حذف الطلب', 'Delete order'],
  'ord.delete.title': ['حذف الطلب؟', 'Delete this order?'],
  'ord.delete.body': [
    'سيُحذف {{name}} وكل بنوده ({{lines}}). لا يمكن التراجع عن الحذف. الطلب المؤكد لا يُحذف، بل يُلغى.',
    '{{name}} and its {{lines}} will be deleted. This cannot be undone. A confirmed order is cancelled, not deleted.',
  ],
  'ord.delete.done': ['حُذف الطلب', 'Order deleted'],
  'ord.edit.locked': [
    'لا يمكن تعديل الطلب بعد تأكيده. استخدم الإلغاء أو الإرجاع بدلًا من التعديل.',
    'This order can no longer be edited after confirmation. Use cancel or return instead.',
  ],
  'ord.new': ['أوردر جديد', 'New order'],
  'ord.search': ['ابحث برقم الأوردر أو العميل', 'Search by order number or customer'],
  'ord.empty': ['لا توجد أوردرات في هذا العرض', 'No orders in this view'],
  'ord.detail.sub': ['كل بنود الأوردر والمدفوعات والحركة.', 'Lines, payments and history for this order.'],
  'ord.confirm': ['تأكيد الأوردر', 'Confirm'],
  'ord.cancel': ['إلغاء', 'Cancel'],
  'ord.ship': ['شحن', 'Ship'],
  'ord.complete': ['إتمام', 'Complete'],
  'ord.pay': ['تسجيل دفعة', 'Record payment'],
  'ord.refund': ['استرداد', 'Refund'],
  'ord.pay.title': ['تسجيل دفعة', 'Record a payment'],
  'ord.pay.sub': ['المتبقي على الأوردر {{amount}}.', '{{amount}} is still outstanding.'],
  'ord.pay.amount': ['المبلغ', 'Amount'],
  'ord.pay.method': ['طريقة الدفع', 'Method'],
  'ord.cancel.title': ['إلغاء الأوردر', 'Cancel the order'],
  'ord.cancel.sub': ['بعد التأكيد، الإلغاء يحتاج موافقة ويرجّع المخزون.', 'After confirmation, cancelling needs approval and returns the stock.'],
  'ord.cancel.reason': ['سبب الإلغاء', 'Reason'],
  'ord.cancelled': ['تم إلغاء الأوردر', 'Order cancelled'],
  'ord.queued': ['الإلغاء يحتاج موافقة — الطلب اتحوّل للموافقات', 'Cancellation needs approval — the request was queued'],
  'ord.confirmed': ['تم تأكيد الأوردر وخصم المخزون', 'Order confirmed and stock issued'],
  'ord.shipped': ['تم شحن الأوردر', 'Order shipped'],
  'ord.completed': ['تم إتمام الأوردر', 'Order completed'],
  'ord.paid.ok': ['تم تسجيل الدفعة', 'Payment recorded'],
  'ord.refunded': ['تم الاسترداد', 'Refunded'],
  'ord.payments': ['المدفوعات', 'Payments'],
  'ord.noPayments': ['لا توجد مدفوعات بعد', 'No payments yet'],
  'ord.history': ['مسار الأوردر', 'Order path'],
  'ord.notes': ['ملاحظات', 'Notes'],
  'ord.new.sub': ['اختر العميل والفرع والمخزن، ثم أضف البنود.', 'Pick the customer, branch and warehouse, then add lines.'],
  'ord.addLine': ['إضافة بند', 'Add line'],
  'ord.created': ['تم إنشاء الأوردر', 'Order created'],
  'ord.needItems': ['أضف بندًا واحدًا على الأقل', 'Add at least one line'],
  'ord.step.draft': ['تم الإنشاء', 'Created'],
  'ord.step.confirmed': ['تأكيد وخصم مخزون', 'Confirmed, stock issued'],
  'ord.step.paid': ['سداد كامل', 'Fully paid'],
  'ord.step.shipped': ['شحن', 'Shipped'],
  'ord.step.completed': ['إتمام', 'Completed'],
  'ord.step.cancelled': ['إلغاء', 'Cancelled'],

  /* ---------- customers ---------- */
  'cus.title': ['العملاء', 'Customers'],
  'cus.sub': ['جهات وأفراد اشتروا من الفروع.', 'Companies and people who buy from the branches.'],
  'cus.name': ['الاسم', 'Name'],
  'cus.email': ['البريد', 'Email'],
  'cus.phone': ['الهاتف', 'Phone'],
  'cus.address': ['العنوان', 'Address'],
  'cus.orders': ['أوردرات', 'Orders'],
  'cus.new': ['عميل جديد', 'New customer'],
  'cus.created': ['تمت إضافة العميل', 'Customer added'],
  'cus.search': ['ابحث بالاسم أو البريد', 'Search by name or email'],

  /* ---------- approvals ---------- */
  'apr.title': ['الموافقات', 'Approvals'],
  'apr.sub': ['طلبات فوق الحد لا تُنفّذ قبل قرار. القرار نفسه مسجّل في التدقيق.', 'Requests above a threshold do not run until someone decides. The decision is audited.'],
  'apr.tab.pending': ['معلّقة', 'Pending'],
  'apr.tab.approved': ['موافَق عليها', 'Approved'],
  'apr.tab.rejected': ['مرفوضة', 'Rejected'],
  'apr.entity': ['الطلب', 'Request'],
  'apr.action': ['الإجراء', 'Action'],
  'apr.requestedBy': ['مقدّم الطلب', 'Requested by'],
  'apr.decidedBy': ['القرار بواسطة', 'Decided by'],
  'apr.when': ['التاريخ', 'When'],
  'apr.payload': ['تفاصيل الطلب', 'Request payload'],
  'apr.approve': ['موافقة', 'Approve'],
  'apr.reject': ['رفض', 'Reject'],
  'apr.comment': ['تعليق القرار', 'Decision note'],
  'apr.requesterNote': ['ملاحظات مقدّم الطلب', 'Requester note'],
  'apr.payload.items': ['الأصناف', 'Items'],
  'apr.payload.lines': ['عدد البنود', 'Line count'],
  'apr.approve.title': ['الموافقة على الطلب', 'Approve request'],
  'apr.reject.title': ['رفض الطلب', 'Reject request'],
  'apr.decision.sub': ['سيُسجّل اسمك وتعليقك على الطلب.', 'Your name and note will be recorded on the request.'],
  'apr.approved': ['تمت الموافقة وتنفيذ الطلب', 'Approved and applied'],
  'apr.rejected': ['تم رفض الطلب', 'Request rejected'],
  'apr.empty': ['لا توجد طلبات في هذه الحالة', 'No requests in this state'],
  'apr.selfNote': ['لا يمكنك الموافقة على طلبك أنت.', 'You cannot approve your own request.'],
  'apr.detail': ['تفاصيل', 'Details'],
  /* why a request exists, in the product's own words */
  /* notification titles by type, and the same reason sentences for the inbox */
  'notif.type.ApprovalRequested': ['طلب موافقة', 'Approval requested'],
  'notif.type.ApprovalDecided': ['قرار على طلبك', 'A decision on your request'],
  'notif.type.LowStock': ['مخزون منخفض', 'Low stock'],
  'notif.type.Info': ['ملخص يومي', 'Daily summary'],
  'notif.decision.approved': ['تمت الموافقة على طلبك', 'Your request was approved'],
  'notif.decision.rejected': ['تم رفض طلبك', 'Your request was rejected'],
  'notif.decided.approved': ['تمت الموافقة على {{reason}}', 'Approved: {{reason}}'],
  'notif.decided.rejected': ['تم رفض {{reason}}', 'Rejected: {{reason}}'],
  'notif.decided.by': [' · بواسطة {{name}}', ' · by {{name}}'],
  'notifications.stock.adjust.large_correction': [
    'تسوية مخزون بمقدار {{quantity}} على الصنف {{productSku}} في مخزن {{warehouseCode}}، أكبر من حد الموافقة ({{threshold}}).',
    'A stock correction of {{quantity}} on {{productSku}} in {{warehouseCode}}, above the approval threshold ({{threshold}}).',
  ],
  'notifications.order.discount.over_ceiling': [
    'خصم {{discount}} ({{discountPercent}}٪) على الأوردر {{orderNumber}} يتجاوز سقف {{roleName}} ({{maxDiscountPercent}}٪).',
    'A discount of {{discount}} ({{discountPercent}}%) on order {{orderNumber}}, above the {{roleName}} ceiling ({{maxDiscountPercent}}%).',
  ],
  'notifications.order.total.over_ceiling': [
    'قيمة الأوردر {{orderNumber}} هي {{orderTotal}}، وهي تتجاوز سقف {{roleName}} ({{maxOrderTotal}}).',
    'Order {{orderNumber}} totals {{orderTotal}}, above the {{roleName}} ceiling ({{maxOrderTotal}}).',
  ],
  'notifications.order.cancel.after_confirmation': [
    'إلغاء الأوردر {{orderNumber}} بعد تأكيده، وحالته الآن {{orderStatus}}.',
    'Cancelling order {{orderNumber}} after it was confirmed; it is currently {{orderStatus}}.',
  ],
  'apr.reason': ['سبب الطلب', 'Why this was raised'],
  'apr.reason.unknown': ['طلب موافقة يحتاج قرارك.', 'An approval request needs your decision.'],
  'approvals.reason.stock.adjust.large_correction': [
    'تسوية مخزون بمقدار {{quantity}} على الصنف {{productSku}} في مخزن {{warehouseCode}}، وهي أكبر من حد الموافقة ({{threshold}}).',
    'A stock correction of {{quantity}} on {{productSku}} in {{warehouseCode}}, above the approval threshold ({{threshold}}).',
  ],
  'approvals.reason.order.discount.over_ceiling': [
    'خصم {{discount}} ({{discountPercent}}٪) على الأوردر {{orderNumber}} يتجاوز سقف {{roleName}} ({{maxDiscountPercent}}٪).',
    'A discount of {{discount}} ({{discountPercent}}%) on order {{orderNumber}}, above the {{roleName}} ceiling ({{maxDiscountPercent}}%).',
  ],
  'approvals.reason.order.total.over_ceiling': [
    'قيمة الأوردر {{orderNumber}} هي {{orderTotal}}، وهي تتجاوز سقف {{roleName}} ({{maxOrderTotal}}).',
    'Order {{orderNumber}} totals {{orderTotal}}, above the {{roleName}} ceiling ({{maxOrderTotal}}).',
  ],
  'approvals.reason.order.cancel.after_confirmation': [
    'إلغاء الأوردر {{orderNumber}} بعد تأكيده، وحالته الآن {{orderStatus}}.',
    'Cancelling order {{orderNumber}} after it was confirmed; it is currently {{orderStatus}}.',
  ],
  'apr.bulk.pick': ['تحديد الطلب', 'Select request'],
  'apr.bulk.selected': ['محدد', 'selected'],
  'apr.bulk.approve': ['موافقة على المحدد', 'Approve selected'],
  'apr.bulk.reject': ['رفض المحدد', 'Reject selected'],
  'apr.bulk.clear': ['إلغاء التحديد', 'Clear'],
  'apr.bulk.results': ['نتيجة التنفيذ', 'Batch result'],
  'apr.bulk.ok': ['تم', 'Done'],
  'apr.bulk.fail': ['لم يتم', 'Refused'],

  /* ---------- approval ceilings ---------- */
  'cei.title': ['سقوف الموافقة', 'Approval ceilings'],
  'cei.sub': [
    'كم يستطيع كل دور أن يوافق عليه قبل أن يصعد الطلب لمستوى أعلى.',
    'How far each role can approve before a request climbs to the next rung.',
  ],
  'cei.ladder': ['السلم', 'The ladder'],
  'cei.ladder.sub': ['مرتّب من الأعلى إلى الأدنى: كل مستوى يقبل ما لا يقبله من تحته.', 'Ordered highest to lowest: each rung approves what the one below it cannot.'],
  'cei.roles': ['الأدوار وسقوفها', 'Roles and their ceilings'],
  'cei.roles.sub': ['الحد الفارغ يعني بلا سقف.', 'An empty limit means no ceiling.'],
  'cei.level': ['المستوى', 'Level'],
  'cei.discount': ['أقصى خصم %', 'Max discount %'],
  'cei.total': ['أقصى قيمة أوردر', 'Max order total'],
  'cei.noCeilingBoth': ['بلا سقف على الخصم أو قيمة الأوردر', 'No ceiling on discount or order value'],
  'cei.noCeiling': ['بلا سقف', 'No ceiling'],
  'cei.canDecide': ['يقرّر', 'Decides'],
  'cei.cannotDecide': ['لا يقرّر', 'Does not decide'],
  'cei.locked': ['لا يمكن تسقيفه', 'Cannot be capped'],
  'cei.save': ['حفظ', 'Save'],
  'cei.saved': ['تم حفظ السقف', 'Ceiling saved'],
  'cei.readonly': ['عرض فقط — لا تملك صلاحية تعديل الأدوار.', 'Read only — you cannot edit roles.'],
  'cei.noLadder': ['سقفك معروض أعلاه. رؤية سقوف بقية الأدوار تحتاج صلاحية إدارة الأدوار.', 'Your own ceiling is shown above. Seeing the rest of the ladder needs the roles permission.'],
  'cei.own': ['سقفك أنت', 'Your ceiling'],
  'cei.err.discount': ['نسبة الخصم غير مسموحة لهذا المستوى.', 'That discount ceiling is not allowed at this level.'],
  'cei.err.total': ['سقف قيمة الأوردر غير مسموح.', 'That order-total ceiling is not allowed.'],
  'cei.err.level': ['مستوى الموافقة غير صالح.', 'That approval level is not valid.'],
  'cei.empty': ['لا توجد أدوار مسجّلة بعد.', 'No roles yet.'],
  'cei.hint': ['اكتب رقمًا أو اتركه فارغًا لبلا سقف.', 'Type a number, or leave it empty for no ceiling.'],

  /* ---------- audit ---------- */
  'aud.title': ['سجل التدقيق', 'Audit trail'],
  'aud.sub': ['كل تعديل على البيانات، بمن فعله ومن أي عنوان، والقيم قبل وبعد.', 'Every change to the data: who made it, from where, and the values before and after.'],
  'aud.entity': ['الكيان', 'Entity'],
  'aud.action': ['الإجراء', 'Action'],
  'aud.user': ['المستخدم', 'User'],
  'aud.ip': ['العنوان', 'IP'],
  'aud.when': ['الوقت', 'Time'],
  'aud.before': ['قبل', 'Before'],
  'aud.after': ['بعد', 'After'],
  'aud.changes': ['التغييرات', 'Changes'],
  'aud.field': ['الحقل', 'Field'],
  'aud.actionOther': ['إجراء آخر', 'Other action'],
  'aud.entityOther': ['كيان آخر', 'Other entity'],
  'aud.rawToken': ['الرمز', 'Raw value'],
  'aud.fieldOther': ['حقل آخر', 'Other field'],
  'aud.traceLine': ['معرّف التتبع', 'Trace id'],
  'aud.empty': ['لا توجد سجلات مطابقة', 'No matching entries'],
  'aud.trace': ['معرّف التتبع', 'Trace'],
  'aud.search': ['ابحث بالكيان أو المعرّف', 'Search by entity or id'],

  /* ---------- reports ---------- */
  'rep.title': ['التقارير', 'Reports'],
  'rep.sub': ['أرقام الفترة من واقع الأوردرات والمدفوعات، لا من تقديرات.', 'Period figures computed from the orders and payments themselves.'],
  'rep.range': ['الفترة', 'Range'],
  'rep.range.7': ['7 أيام', '7 days'],
  'rep.range.30': ['30 يومًا', '30 days'],
  'rep.range.90': ['90 يومًا', '90 days'],
  'rep.sales': ['ملخص المبيعات', 'Sales summary'],
  'rep.lowstock': ['الأصناف تحت حد الطلب', 'Below reorder level'],
  'rep.revenue': ['الإيراد', 'Revenue'],
  'rep.invoiced': ['المحجوز', 'Reserved'],
  'rep.collected': ['المحصّل', 'Collected'],
  'rep.aovInvoiced': ['متوسط الأوردر المحجوز', 'Average reserved order'],
  'rep.orders': ['عدد الأوردرات', 'Orders'],
  'rep.aov': ['متوسط الأوردر', 'Average order'],
  'rep.bybranch': ['حسب الفرع', 'By branch'],
  'rep.share': ['النسبة', 'Share'],
  'rep.export': ['تنزيل Excel', 'Download Excel'],
  'rep.exportAll': ['تنزيل التقرير الكامل', 'Download the full report'],
  'rep.print': ['طباعة', 'Print'],

  /* ---------- users & roles ---------- */
  'usr.title': ['المستخدمون', 'Users'],
  'usr.sub': ['الحسابات التي تدخل النظام، وأدوارها وحالتها.', 'The accounts that sign in, with their roles and state.'],
  'usr.email': ['البريد', 'Email'],
  'usr.name': ['الاسم', 'Name'],
  'usr.roles': ['الأدوار', 'Roles'],
  'usr.lastLogin': ['آخر دخول', 'Last sign-in'],
  'usr.locked': ['مقفول', 'Locked'],
  'usr.active': ['مفعّل', 'Active'],
  'usr.disabled': ['موقوف', 'Disabled'],
  'usr.new': ['مستخدم جديد', 'New user'],
  'usr.password': ['كلمة المرور', 'Password'],
  'usr.lock': ['قفل', 'Lock'],
  'usr.unlock': ['فتح القفل', 'Unlock'],
  'usr.created': ['تم إنشاء المستخدم', 'User created'],
  'usr.search': ['ابحث بالاسم أو البريد', 'Search by name or email'],
  'usr.never': ['لم يدخل بعد', 'Never'],
  'usr.permissions': ['الصلاحيات', 'Permissions'],
  'rol.desc.Accountant': ['يطّلع على المدفوعات والتقارير، ولا يعدّل المخزون.', 'Reads payments and reports; cannot change stock.'],
  'rol.desc.Admin': ['يدير المستخدمين والأدوار وسقوف الموافقة.', 'Runs users, roles and approval ceilings.'],
  'rol.desc.Auditor': ['يطّلع على كل شيء ويدقّق، بلا تعديل.', 'Sees and audits everything, changes nothing.'],
  'rol.desc.BranchManager': ['يدير أوردرات فرعه ويوافق داخل سقفه.', 'Runs its branch and approves inside its ceiling.'],
  'rol.desc.GeneralManager': ['يوافق على كل الطلبات بلا سقف.', 'Approves any request; no ceiling.'],
  'rol.desc.SalesAgent': ['ينشئ الأوردرات ويسجّل الدفعات داخل سقفه.', 'Creates orders and records payments inside its ceiling.'],
  'rol.desc.SuperAdmin': ['صلاحية كاملة على النظام.', 'Full control of the system.'],
  'rol.desc.WarehouseKeeper': ['يستلم ويصرف المخزون داخل مخزنه.', 'Receives and issues stock in its warehouse.'],
  'rol.other': ['دور مخصّص', 'Custom role'],
  'rol.title': ['الأدوار والصلاحيات', 'Roles & permissions'],
  'rol.sub': ['كل دور مجموعة صلاحيات، والقائمة تُطبَّق على الـAPI نفسه.', 'Each role is a bundle of permissions enforced by the API itself.'],
  'rol.name': ['الدور', 'Role'],
  'rol.permissions': ['الصلاحيات', 'Permissions'],
  'rol.count': ['عدد الصلاحيات', 'Permissions'],
  'rol.system': ['دور نظام', 'System'],
  'rol.users': ['مستخدمون', 'Users'],
  'rol.new': ['دور جديد', 'New role'],
  'rol.save': ['حفظ الصلاحيات', 'Save permissions'],
  'rol.saved': ['تم تحديث صلاحيات الدور', 'Role permissions updated'],

  /* ---------- organization ---------- */
  'org.title': ['الفروع والمخازن', 'Branches & warehouses'],
  'org.sub': ['الهيكل الذي تُسجَّل عليه الأوردرات والأرصدة.', 'The structure orders and balances are recorded against.'],
  'org.tab.branches': ['الفروع', 'Branches'],
  'org.tab.warehouses': ['المخازن', 'Warehouses'],
  'org.code': ['الكود', 'Code'],
  'org.address': ['العنوان', 'Address'],
  'org.phone': ['الهاتف', 'Phone'],
  'org.warehouses': ['مخازن', 'Warehouses'],
  'org.employees': ['موظفون', 'Employees'],
  'org.newBranch': ['فرع جديد', 'New branch'],
  'org.newWarehouse': ['مخزن جديد', 'New warehouse'],
  'org.created': ['تمت الإضافة', 'Added'],
  'emp.title': ['الموظفون', 'Employees'],
  'emp.sub': ['من يعمل في كل فرع، ومن منهم له حساب دخول.', 'Who works in each branch, and which of them can sign in.'],
  'emp.number': ['الرقم', 'No.'],
  'emp.name': ['الاسم', 'Name'],
  'emp.position': ['الوظيفة', 'Position'],
  'emp.hireDate': ['تاريخ التعيين', 'Hired'],
  'emp.salary': ['الراتب', 'Salary'],
  'emp.account': ['حساب دخول', 'Login'],
  'emp.new': ['موظف جديد', 'New employee'],
  'emp.created': ['تمت إضافة الموظف', 'Employee added'],
  'emp.none': ['بدون حساب', 'No account'],

  /* ---------- destructive + edit actions ---------- */
  'common.deleteTitle': ['حذف {{name}}؟', 'Delete {{name}}?'],
  'common.deleteBody': [
    'سيُحذف هذا السجل نهائيًا ولا يمكن التراجع عنه.',
    'This record is removed permanently and cannot be undone.',
  ],
  'common.deleted': ['تم الحذف', 'Deleted'],
  'common.updated': ['تم حفظ التعديل', 'Changes saved'],
  'cus.edit': ['تعديل العميل', 'Edit customer'],
  'cus.updated': ['تم تعديل العميل', 'Customer updated'],
  'cat.editProduct': ['تعديل الصنف', 'Edit product'],
  'cat.deleted': ['تم حذف الصنف', 'Product deleted'],
  'cat.category.deleted': ['تم حذف التصنيف', 'Category deleted'],
  'cat.editCategory': ['تعديل التصنيف', 'Edit category'],
  'cat.category.updated': ['تم تعديل التصنيف', 'Category updated'],
  'org.editBranch': ['تعديل الفرع', 'Edit branch'],
  'org.editWarehouse': ['تعديل المخزن', 'Edit warehouse'],
  'org.updated': ['تم تعديل السجل', 'Record updated'],
  'org.deleted': ['تم حذف السجل', 'Record deleted'],
  'emp.edit': ['تعديل الموظف', 'Edit employee'],
  'emp.updated': ['تم تعديل الموظف', 'Employee updated'],
  'usr.edit': ['تعديل المستخدم', 'Edit user'],
  'usr.updated': ['تم تعديل المستخدم', 'User updated'],
  'roles.deleted': ['تم حذف الدور', 'Role deleted'],
}

export type DictKey = keyof typeof dict

type I18nValue = {
  lang: Lang
  dir: 'rtl' | 'ltr'
  setLang: (l: Lang) => void
  toggle: () => void
  t: (key: DictKey, vars?: Record<string, string | number>) => string
  isRTL: boolean
}

const I18nContext = createContext<I18nValue | null>(null)

const LANG_KEY = 'daftar.lang'

export function I18nProvider({ children }: { children: ReactNode }) {
  const [lang, setLangState] = useState<Lang>(() => {
    const stored = localStorage.getItem(LANG_KEY)
    return stored === 'en' ? 'en' : 'ar'
  })

  const dir = lang === 'ar' ? 'rtl' : 'ltr'

  useEffect(() => {
    document.documentElement.lang = lang
    document.documentElement.dir = dir
    localStorage.setItem(LANG_KEY, lang)
  }, [lang, dir])

  const setLang = useCallback((l: Lang) => setLangState(l), [])
  const toggle = useCallback(() => setLangState((p) => (p === 'ar' ? 'en' : 'ar')), [])

  const t = useCallback(
    (key: DictKey, vars?: Record<string, string | number>) => {
      const entry = dict[key]
      let out = entry ? entry[lang === 'ar' ? 0 : 1] : key
      if (vars) {
        for (const [k, v] of Object.entries(vars)) out = out.replaceAll(`{{${k}}}`, String(v))
      }
      return out
    },
    [lang],
  )

  const value = useMemo<I18nValue>(
    () => ({ lang, dir, setLang, toggle, t, isRTL: dir === 'rtl' }),
    [lang, dir, setLang, toggle, t],
  )

  return <I18nContext.Provider value={value}>{children}</I18nContext.Provider>
}

export function useI18n() {
  const ctx = useContext(I18nContext)
  if (!ctx) throw new Error('useI18n outside provider')
  return ctx
}

/** Label lookup for API enum values (OrderStatus, MovementType, …). */
const enums: Record<string, [string, string]> = {
  Draft: ['مسوّدة', 'Draft'],
  Confirmed: ['مؤكّد', 'Confirmed'],
  Paid: ['مدفوع', 'Paid'],
  Shipped: ['تم الشحن', 'Shipped'],
  Completed: ['مكتمل', 'Completed'],
  Cancelled: ['ملغي', 'Cancelled'],
  Pending: ['معلّق', 'Pending'],
  Approved: ['موافَق عليه', 'Approved'],
  Rejected: ['مرفوض', 'Rejected'],
  Failed: ['فاشل', 'Failed'],
  Refunded: ['مسترد', 'Refunded'],
  Unpaid: ['غير مدفوع', 'Unpaid'],
  Partial: ['مدفوع جزئيًا', 'Partially paid'],
  PartiallyPaid: ['مدفوع جزئيًا', 'Partially paid'],
  Overpaid: ['مدفوع بالزيادة', 'Overpaid'],
  Receipt: ['استلام', 'Receipt'],
  Issue: ['صرف', 'Issue'],
  Transfer: ['تحويل', 'Transfer'],
  Adjustment: ['تسوية', 'Adjustment'],
  Return: ['مرتجع', 'Return'],
  Cash: ['نقدي', 'Cash'],
  Card: ['بطاقة', 'Card'],
  BankTransfer: ['تحويل بنكي', 'Bank transfer'],
  Wallet: ['محفظة', 'Wallet'],
  Info: ['معلومة', 'Info'],
  ApprovalRequested: ['طلب موافقة', 'Approval requested'],
  ApprovalDecided: ['قرار موافقة', 'Approval decided'],
  LowStock: ['مخزون منخفض', 'Low stock'],
  OrderStatusChanged: ['تغيّر حالة أوردر', 'Order status changed'],
  AccountLocked: ['قفل حساب', 'Account locked'],
  PaymentReceived: ['دفعة مستلمة', 'Payment received'],
  StockItem: ['صنف مخزون', 'Stock item'],
  Order: ['أوردر', 'Order'],
  Product: ['صنف', 'Product'],
  Payment: ['دفعة', 'Payment'],
  ApprovalRequest: ['طلب موافقة', 'Approval request'],
  User: ['مستخدم', 'User'],
  Role: ['دور', 'Role'],
  Branch: ['فرع', 'Branch'],
  Warehouse: ['مخزن', 'Warehouse'],
  Employee: ['موظف', 'Employee'],
  Customer: ['عميل', 'Customer'],
  Category: ['تصنيف', 'Category'],
  Create: ['إنشاء', 'Create'],
  Update: ['تعديل', 'Update'],
  Delete: ['حذف', 'Delete'],
  Approve: ['موافقة', 'Approve'],
  Reject: ['رفض', 'Reject'],
  Cancel: ['إلغاء', 'Cancel'],
  AdjustStock: ['تسوية مخزون', 'Stock adjustment'],
  CancelOrder: ['إلغاء أوردر', 'Order cancellation'],
  ApplyDiscount: ['خصم', 'Discount'],
  'order.discount': ['خصم فوق الحد', 'Discount above threshold'],
  'order.total': ['قيمة أوردر فوق الحد', 'Order total above threshold'],
  /* seeded role names, so the ladder reads in Arabic */
  SalesAgent: ['مندوب مبيعات', 'Sales agent'],
  BranchManager: ['مدير فرع', 'Branch manager'],
  GeneralManager: ['مدير عام', 'General manager'],
  Admin: ['مسؤول النظام', 'Admin'],
  SuperAdmin: ['المسؤول الأعلى', 'Super admin'],
  Accountant: ['محاسب', 'Accountant'],
  Auditor: ['مراجع', 'Auditor'],
  WarehouseKeeper: ['أمين مخزن', 'Warehouse keeper'],
  'order.created': ['أوردر جديد', 'Order created'],
  'order.status': ['تغيّر حالة أوردر', 'Order status changed'],
  'payment.completed': ['دفعة مكتملة', 'Payment completed'],
  'payment.refunded': ['استرداد دفعة', 'Payment refunded'],
  'stock.low': ['مخزون منخفض', 'Low stock'],
  'user.locked': ['قفل حساب', 'Account locked'],
  'approval.requested': ['طلب موافقة', 'Approval requested'],
  'approval.decided': ['قرار موافقة', 'Approval decided'],
  Notification: ['إشعار', 'Notification'],
  AuditLog: ['سجل تدقيق', 'Audit entry'],
  'stock.adjust': ['تسوية مخزون', 'Stock adjustment'],
  'order.cancel': ['إلغاء أوردر', 'Order cancellation'],
  'order.confirm': ['تأكيد أوردر', 'Order confirmation'],
  'payment.record': ['تسجيل دفعة', 'Payment recorded'],
  'payment.refund': ['استرداد', 'Refund'],
  'auth.login': ['دخول', 'Sign in'],
  /* permission codes, so the roles screen never prints the API's own tokens */
  'approvals.read': ['عرض الموافقات', 'View approvals'],
  'approvals.decide': ['قرار الموافقات', 'Decide approvals'],
  'audit.read': ['عرض سجل التدقيق', 'View audit trail'],
  'branches.read': ['عرض الفروع', 'View branches'],
  'branches.write': ['إدارة الفروع', 'Manage branches'],
  'employees.read': ['عرض الموظفين', 'View employees'],
  'employees.write': ['إدارة الموظفين', 'Manage employees'],
  'hangfire.manage': ['إدارة المهام الخلفية', 'Manage background jobs'],
  'orders.read': ['عرض الأوردرات', 'View orders'],
  'orders.write': ['إدارة الأوردرات', 'Manage orders'],
  'payments.read': ['عرض المدفوعات', 'View payments'],
  'payments.write': ['تسجيل المدفوعات', 'Record payments'],
  'products.read': ['عرض الأصناف', 'View products'],
  'products.write': ['إدارة الأصناف', 'Manage products'],
  'reports.read': ['عرض التقارير', 'View reports'],
  'roles.read': ['عرض الأدوار', 'View roles'],
  'roles.write': ['إدارة الأدوار', 'Manage roles'],
  'stock.read': ['عرض المخزون', 'View stock'],
  'users.read': ['عرض المستخدمين', 'View users'],
  'users.write': ['إدارة المستخدمين', 'Manage users'],
  'warehouses.read': ['عرض المخازن', 'View warehouses'],
  'warehouses.write': ['إدارة المخازن', 'Manage warehouses'],
  /* the eight system roles describe themselves in Arabic, not in the API's English */
  'Branch Manager': ['مدير فرع', 'Branch manager'],
  'Warehouse Keeper': ['أمين مخزن', 'Warehouse keeper'],
  'Sales Agent': ['مندوب مبيعات', 'Sales agent'],
  /* audit verbs the API writes as action names */
  Confirm: ['تأكيد', 'Confirm'],
  Complete: ['إتمام', 'Complete'],
  Ship: ['شحن', 'Ship'],
  Record: ['تسجيل', 'Record'],
  Login: ['دخول', 'Login'],
  Logout: ['خروج', 'Logout'],
  Adjust: ['تسوية', 'Adjust'],
  'Permissions update': ['تعديل صلاحيات', 'Permissions update'],
  PermissionsUpdate: ['تعديل صلاحيات', 'Permissions update'],
  'Role change': ['تغيير أدوار', 'Role change'],
  RoleChange: ['تغيير أدوار', 'Role change'],
  Lock: ['قفل حساب', 'Lock'],
  Unlock: ['فتح حساب', 'Unlock'],
  Register: ['تسجيل حساب', 'Register'],
  'Password reset': ['إعادة تعيين كلمة المرور', 'Password reset'],
  Refund: ['استرداد', 'Refund'],
  /* entity names, including the aliases older rows carry */
  'Stock level': ['صنف مخزون', 'Stock level'],
  StockLevel: ['صنف مخزون', 'Stock level'],
  Approval: ['طلب موافقة', 'Approval'],
  'Audit entry': ['سجل تدقيق', 'Audit entry'],
  /* changed-field names, so the audit diff does not read in two languages */
  DiscountPercent: ['نسبة الخصم', 'Discount %'],
  OrderTotal: ['إجمالي الأوردر', 'Order total'],
  RequiredApprovalLevel: ['مستوى الموافقة المطلوب', 'Required approval level'],
  MaxDiscountPercent: ['سقف الخصم', 'Discount ceiling'],
  MaxOrderTotal: ['سقف قيمة الأوردر', 'Order ceiling'],
  EntityId: ['المعرّف', 'Entity id'],
  ProductId: ['الصنف', 'Product'],
  ProductName: ['الصنف', 'Product'],
  WarehouseId: ['المخزن', 'Warehouse'],
  WarehouseCode: ['كود المخزن', 'Warehouse code'],
  BranchId: ['الفرع', 'Branch'],
  CustomerId: ['العميل', 'Customer'],
  Items: ['البنود', 'Items'],
  MovementType: ['نوع الحركة', 'Movement type'],
  Threshold: ['حد الموافقة', 'Threshold'],
  OrderId: ['الأوردر', 'Order'],
  Quantity: ['الكمية', 'Quantity'],
  ReorderLevel: ['حد الطلب', 'Reorder level'],
  Status: ['الحالة', 'Status'],
  PaymentStatus: ['حالة الدفع', 'Payment status'],
  Total: ['الإجمالي', 'Total'],
  SubTotal: ['قبل الخصم', 'Subtotal'],
  Discount: ['الخصم', 'Discount'],
  Tax: ['الضريبة', 'Tax'],
  Notes: ['ملاحظات', 'Notes'],
  Price: ['السعر', 'Price'],
  CostPrice: ['التكلفة', 'Cost price'],
  SalePrice: ['سعر البيع', 'Sale price'],
  IsActive: ['مُفعّل', 'Active'],
  Roles: ['الأدوار', 'Roles'],
  FullName: ['الاسم', 'Full name'],
  Email: ['البريد', 'Email'],
  PhoneNumber: ['الهاتف', 'Phone'],
  Address: ['العنوان', 'Address'],
  PaidAmount: ['المدفوع', 'Paid'],
  RemainingAmount: ['المتبقي', 'Remaining'],
  OrderNumber: ['رقم الأوردر', 'Order number'],
  ApprovalLevel: ['مستوى الموافقة', 'Approval level'],
  UpdatedAt: ['آخر تعديل', 'Updated'],
  LastLoginAtUtc: ['آخر دخول', 'Last login'],
  LastLoginAt: ['آخر دخول', 'Last login'],
  LockoutEndUtc: ['نهاية الإيقاف', 'Lockout end'],
  IsLockedOut: ['موقوف', 'Locked out'],
  IsDeleted: ['محذوف', 'Deleted'],
  DeletedAt: ['تاريخ الحذف', 'Deleted at'],
  CreatedBy: ['أنشأه', 'Created by'],
  UpdatedBy: ['عدّله', 'Updated by'],
  SecurityStamp: ['بصمة الأمان', 'Security stamp'],
  PasswordHash: ['كلمة المرور', 'Password hash'],
  EmailConfirmed: ['البريد مؤكَّد', 'Email confirmed'],
  RefreshToken: ['رمز التجديد', 'Refresh token'],
  Permissions: ['الصلاحيات', 'Permissions'],
  RoleName: ['الدور', 'Role'],
  Amount: ['المبلغ', 'Amount'],
  Method: ['طريقة الدفع', 'Method'],
  Reference: ['المرجع', 'Reference'],
  Reason: ['السبب', 'Reason'],
  Type: ['النوع', 'Type'],
  EntityName: ['الكيان', 'Entity'],
  CreatedAt: ['تاريخ الإنشاء', 'Created'],
}

/**
 * A backend token that has no label still has to read like words, never like a
 * token: "order.total" becomes "Order total", "MaxDiscountPercent" becomes
 * "Max discount percent". Arabic falls back to that readable English rather than
 * printing the raw value.
 */
export const humanize = (value: string) => {
  const last = value.split('.').pop() ?? value
  const words = last
    .replace(/([a-z0-9])([A-Z])/g, '$1 $2')
    .replace(/[_-]+/g, ' ')
    .trim()
  if (!words) return value
  return words.charAt(0).toUpperCase() + words.slice(1).toLowerCase()
}

/** Whether a value has a hand-written label, so a screen can choose its own
 *  fallback instead of letting a raw token reach an Arabic interface. */
export const hasEnumLabel = (value: string | null | undefined) => !!value && !!enums[value]

/** Whether the UI dictionary has this key, so a dynamic key can fall back
 *  instead of printing itself. */
export const hasDictKey = (key: string) => Object.prototype.hasOwnProperty.call(dict, key)

/** Case-insensitive lookup, for the camelCase field keys the API sends
 *  ("lastLoginAtUtc") against the PascalCase names in the dictionary. */
const enumIndex = new Map(Object.keys(enums).map((k) => [k.toLowerCase(), k]))

export const enumLabelFor = (value: string | null | undefined, lang: Lang): string | null => {
  if (!value) return null
  const key = enums[value] ? value : enumIndex.get(value.toLowerCase())
  return key ? enums[key][lang === 'ar' ? 0 : 1] : null
}

export const useEnumLabel = () => {
  const { lang } = useI18n()
  return (value: string | null | undefined) => {
    if (!value) return '—'
    const entry = enums[value]
    if (entry) return entry[lang === 'ar' ? 0 : 1]
    // An untranslated value reaches the screen as readable words, never as the
    // raw token; development says which one is missing so it can be labelled.
    if (import.meta.env.DEV) console.warn(`[i18n] no label for enum value "${value}"`)
    return humanize(value)
  }
}
