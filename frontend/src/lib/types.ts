/* DTO shapes mirrored from Erp.Application.DTOs — keep in step with the API. */

export type BranchProfile = {
  address: string | null
  phone: string | null
  workingHours: string | null
  managerName: string | null
  latitude: number | null
  longitude: number | null
  hasCoordinates: boolean
}

export type Branch = {
  id: string
  code: string
  name: string
  address: string | null
  phone: string | null
  isActive: boolean
  warehouseCount: number
  employeeCount: number
  createdAt: string
  /** The branch profile: address, phone, hours, manager, and the point on the map. */
  profile?: BranchProfile | null
}

export type Warehouse = {
  id: string
  code: string
  name: string
  branchId: string
  branchName: string
  isActive: boolean
  createdAt: string
}

export type Employee = {
  id: string
  employeeNumber: string
  fullName: string
  branchId: string
  branchName: string
  userId: string | null
  position: string
  hireDate: string
  salary: number
  isActive: boolean
}

export type Category = {
  id: string
  name: string
  parentId: string | null
  parentName: string | null
  productCount: number
}

export type Product = {
  id: string
  sku: string
  name: string
  description: string | null
  categoryId: string
  categoryName: string
  unitPrice: number
  costPrice: number
  reorderLevel: number
  isActive: boolean
  totalStock: number
  createdAt: string
}

export type ProductStock = {
  warehouseId: string
  warehouseName: string
  quantity: number
  reorderLevel: number
  belowReorderLevel: boolean
}

export type StockLevel = {
  productId: string
  sku: string
  productName: string
  warehouseId: string
  warehouseName: string
  quantity: number
  reorderLevel: number
  belowReorderLevel: boolean
}

export type StockMovement = {
  id: string
  productId: string
  sku: string
  productName: string
  warehouseId: string
  warehouseName: string
  quantity: number
  type: string
  reference: string | null
  notes: string | null
  occurredAt: string
}

export type Customer = {
  id: string
  name: string
  email: string | null
  phone: string | null
  address: string | null
  orderCount: number
  createdAt: string
}

export type OrderItem = {
  id: string
  productId: string
  sku: string
  productName: string
  quantity: number
  unitPrice: number
  lineTotal: number
}

export type Order = {
  id: string
  orderNumber: string
  /** Who raised the order: what tells a salesperson's own order from someone
   *  else's, and a branch manager's branch from the rest. */
  createdBy?: string
  createdByName?: string | null
  customerId: string
  customerName: string
  branchId: string
  branchName: string
  warehouseId: string
  warehouseName: string
  status: string
  paymentStatus: string
  subTotal: number
  discount: number
  tax: number
  total: number
  paidAmount: number
  notes: string | null
  cancellationReason: string | null
  confirmedAtUtc: string | null
  completedAtUtc: string | null
  createdAt: string
  items: OrderItem[]
}

export type Payment = {
  id: string
  orderId: string
  amount: number
  method: string
  status: string
  reference: string | null
  paidAtUtc: string | null
  createdAt: string
}

export type Approval = {
  id: string
  entityType: string
  entityId: string
  action: string
  requestedByUserId: string
  requestedByName: string
  status: string
  reviewedByUserId: string | null
  reviewedByName: string | null
  reviewedAtUtc: string | null
  comments: string | null
  decisionComments: string | null
  /** Which rung this request sits on. Absent on older payloads. */
  requiredApprovalLevel?: number | null
  /** Roles that can decide it at that level. */
  awaitingRoles?: string[] | null
  /** Whether the signed-in user can decide it now. */
  canDecide?: boolean | null
  /** Stable reason for the request; null on rows written before it existed. */
  reasonCode?: string | null
  /** Display-ready facts for the reason sentence, keyed by name. */
  details?: Record<string, string> | null
  payloadJson: string | null
  createdAt: string
}

export type AuditLog = {
  id: string
  userId: string | null
  action: string
  entityName: string
  entityId: string | null
  oldValuesJson: string | null
  newValuesJson: string | null
  ipAddress: string | null
  traceId: string | null
  timestamp: string
  /** Structured diff from the API; falls back to the JSON columns when absent. */
  changes?: { field: string; oldValue: unknown; newValue: unknown }[] | null
}

/** One entry of GET /audit-logs/fields: the fields each entity can report. */
export type AuditFieldCatalogue = {
  entity: string
  fields: { key: string; label: string }[]
}

export type Notification = {
  id: string
  title: string
  body: string
  type: string
  isRead: boolean
  createdAt: string
  readAtUtc: string | null
  /** Stable reason; null on rows written before it existed. */
  reasonCode?: string | null
  /** Display-ready facts for the reason sentence. */
  details?: Record<string, string> | null
}

export type SalesSummary = {
  from: string
  to: string
  orderCount: number
  /** المحجوز: orders that left draft, cancellations excluded. */
  invoicedAmount: number
  /** المحصّل: completed payments received in the period, dated by receipt. */
  collectedAmount: number
  averageInvoicedOrderValue: number
  byBranch: {
    branchId: string
    branchName: string
    orderCount: number
    invoicedAmount: number
    collectedAmount: number
  }[]
}

export type LowStock = {
  productId: string
  sku: string
  productName: string
  warehouseId: string
  warehouseName: string
  quantity: number
  reorderLevel: number
}

export type User = {
  id: string
  email: string
  fullName: string
  phoneNumber: string | null
  isActive: boolean
  isLockedOut: boolean
  lockoutEndUtc: string | null
  lastLoginAtUtc: string | null
  createdAt: string
  roles: string[]
  permissions: string[]
}

export type Role = {
  id: string
  name: string
  description: string | null
  isSystemRole: boolean
  permissions: string[]
  /** Ceiling fields; present on the roles list since the approval-level work. */
  approvalLevel?: number | null
  maxDiscountPercent?: number | null
  maxOrderTotal?: number | null
}

export type Permission = { code: string; group: string; description: string | null }

/** One rung of the approval ladder. Names are read tolerantly because the API
 *  returns the role either as roleId/roleName or as id/name. */
export type ApprovalChainStep = {
  roleId?: string
  id?: string
  roleName?: string
  name?: string
  approvalLevel: number
  maxDiscountPercent: number | null
  maxOrderTotal: number | null
  canDecide: boolean
}
