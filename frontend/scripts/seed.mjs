/* Seeds the running API with a realistic working day, through the public endpoints only.
   Nothing is mocked: every row below is created by the API itself. */

const BASE = 'http://127.0.0.1:5080/api/v1'

/* Local development accounts. Override these when your API seed uses different
   ones; the front end never needs to know them. The default password is the same
   development fixture the API uses, and the API refuses it outside Development. */
const ADMIN_EMAIL = process.env.SEED_ADMIN_EMAIL ?? 'admin@erp.local'
const ADMIN_PASSWORD = process.env.SEED_ADMIN_PASSWORD ?? 'ChangeMe-Development-Only-1'
const APPROVER_EMAIL = process.env.SEED_APPROVER_EMAIL ?? 'nadia@erp.local'
const APPROVER_PASSWORD = process.env.SEED_APPROVER_PASSWORD ?? 'ChangeMe-Development-Only-1'

const call = async (path, { method = 'GET', body, token } = {}) => {
  const res = await fetch(BASE + path, {
    method,
    headers: {
      'Content-Type': 'application/json',
      Accept: 'application/json',
      ...(token ? { Authorization: `Bearer ${token}` } : {}),
    },
    body: body === undefined ? undefined : JSON.stringify(body),
  })
  const text = await res.text()
  let data = null
  try {
    data = text ? JSON.parse(text) : null
  } catch {
    data = text
  }
  return { status: res.status, data }
}

const login = async (email, password) => {
  const r = await call('/auth/login', { method: 'POST', body: { email, password } })
  if (r.status !== 200) throw new Error(`login ${email} -> ${r.status} ${JSON.stringify(r.data)}`)
  return r.data.accessToken
}

const main = async () => {
  const admin = await login(ADMIN_EMAIL, ADMIN_PASSWORD)
  console.log('signed in as admin')

  const customers = (await call('/customers?pageSize=20', { token: admin })).data.items
  const branches = (await call('/branches?pageSize=20', { token: admin })).data.items
  const warehouses = (await call('/warehouses?pageSize=20', { token: admin })).data.items
  const products = (await call('/products?pageSize=50', { token: admin })).data.items

  const cairo = branches.find((b) => b.code === 'CAI')
  const alex = branches.find((b) => b.code === 'ALX')
  const cairoW = warehouses.find((w) => w.code === 'CAI-W1')
  const cairoW2 = warehouses.find((w) => w.code === 'CAI-W2')
  const alexW = warehouses.find((w) => w.code === 'ALX-W1')
  const bySku = (sku) => products.find((p) => p.sku === sku)

  /* ---------- a second operator, so approvals have a real approver ---------- */
  const existingUsers = (await call('/users?pageSize=50', { token: admin })).data.items
  let nadia = existingUsers.find((u) => u.email === APPROVER_EMAIL)
  if (!nadia) {
    const created = await call('/users', {
      method: 'POST',
      token: admin,
      body: {
        email: APPROVER_EMAIL,
        password: APPROVER_PASSWORD,
        fullName: 'Nadia Fouad',
        phoneNumber: '+20 100 555 7788',
        roles: ['Admin'],
      },
    })
    nadia = created.data
    console.log('created user nadia', created.status)
  }

  /* ---------- orders across the day ---------- */
  const plan = [
    { customer: 0, branch: cairo, warehouse: cairoW, items: [['STA-1001', 10], ['STA-1002', 4]], pay: 'full', then: 'complete' },
    { customer: 1, branch: cairo, warehouse: cairoW, items: [['ELE-2003', 6], ['ELE-2002', 2]], pay: 'partial' },
    { customer: 2, branch: alex, warehouse: alexW, items: [['OFF-3001', 1]], pay: 'full', then: 'ship' },
    { customer: 0, branch: cairo, warehouse: cairoW, items: [['STA-1003', 12]], pay: 'none' },
    { customer: 1, branch: alex, warehouse: alexW, items: [['ELE-2001', 2], ['ELE-2003', 2]], pay: 'full' },
    { customer: 2, branch: cairo, warehouse: cairoW, items: [['STA-1002', 3], ['STA-1001', 5]], pay: 'none', draft: true },
    { customer: 1, branch: cairo, warehouse: cairoW, items: [['OFF-3002', 2]], pay: 'full', then: 'complete' },
    { customer: 2, branch: alex, warehouse: alexW, items: [['ELE-2002', 1]], pay: 'none', cancel: true },
    { customer: 0, branch: cairo, warehouse: cairoW, items: [['STA-1001', 8], ['STA-1003', 6]], pay: 'partial' },
    { customer: 1, branch: alex, warehouse: alexW, items: [['ELE-2001', 1]], pay: 'full', then: 'ship' },
  ]

  const created = []
  for (const [i, row] of plan.entries()) {
    const customer = customers[row.customer % customers.length]
    const order = await call('/orders', {
      method: 'POST',
      token: admin,
      body: {
        customerId: customer.id,
        branchId: row.branch.id,
        warehouseId: row.warehouse.id,
        items: row.items.map(([sku, qty]) => ({ productId: bySku(sku).id, quantity: qty })),
        discount: 0,
        tax: 0,
        notes: i % 3 === 0 ? 'طلب عميل مؤسسي — تسليم المستودع' : null,
      },
    })
    if (order.status !== 201) {
      console.log('order create failed', order.status, JSON.stringify(order.data).slice(0, 200))
      continue
    }
    const o = order.data
    created.push(o)

    if (row.draft) continue

    const confirm = await call(`/orders/${o.id}/confirm`, { method: 'POST', token: admin })
    if (confirm.status >= 300) console.log('confirm failed', confirm.status, JSON.stringify(confirm.data).slice(0, 160))

    if (row.cancel) {
      const cancel = await call(`/orders/${o.id}/cancel`, {
        method: 'POST',
        token: admin,
        body: { reason: 'العميل غيّر الطلب' },
      })
      if (cancel.status >= 300) console.log('cancel failed', cancel.status, JSON.stringify(cancel.data).slice(0, 160))
      continue
    }

    const total = o.total
    if (row.pay === 'partial') {
      const p = await call(`/orders/${o.id}/payments`, {
        method: 'POST',
        token: admin,
        body: { amount: Math.round(total * 0.4 * 100) / 100, method: 2, reference: 'TRF-' + o.orderNumber.slice(-5) },
      })
      if (p.status !== 201) console.log('partial payment failed', p.status, JSON.stringify(p.data).slice(0, 160))
    }
    if (row.pay === 'full') {
      const p = await call(`/orders/${o.id}/payments`, {
        method: 'POST',
        token: admin,
        body: { amount: total, method: 1, reference: 'CARD-' + o.orderNumber.slice(-5) },
      })
      if (p.status !== 201) console.log('payment failed', p.status, JSON.stringify(p.data).slice(0, 160))
    }

    if (row.then === 'ship') {
      const s = await call(`/orders/${o.id}/ship`, { method: 'POST', token: admin })
      if (s.status >= 300) console.log('ship failed', s.status, JSON.stringify(s.data).slice(0, 160))
    }
    if (row.then === 'complete') {
      const s1 = await call(`/orders/${o.id}/ship`, { method: 'POST', token: admin })
      if (s1.status >= 300) console.log('ship failed', s1.status, JSON.stringify(s1.data).slice(0, 160))
      const s2 = await call(`/orders/${o.id}/complete`, { method: 'POST', token: admin })
      if (s2.status >= 300) console.log('complete failed', s2.status, JSON.stringify(s2.data).slice(0, 160))
    }
  }
  console.log('orders created:', created.length)

  /* ---------- stock: bring one line under its reorder level, queue two approvals ---------- */
  const sta1003 = bySku('STA-1003')
  for (let i = 0; i < 3; i++) {
    const r = await call('/stock/adjustments', {
      method: 'POST',
      token: admin,
      body: {
        productId: sta1003.id,
        warehouseId: cairoW.id,
        quantity: -25,
        type: 3,
        reference: 'CNT-' + (i + 1),
        notes: 'جرد أسبوعي — فروق',
      },
    })
    console.log('adjust -25', r.status)
  }

  const pending = await call('/stock/adjustments', {
    method: 'POST',
    token: admin,
    body: {
      productId: bySku('STA-1001').id,
      warehouseId: cairoW.id,
      quantity: -60,
      type: 3,
      reference: 'DMG-2212',
      notes: 'تلف في النقل — محتاج موافقة',
    },
  })
  console.log('adjust -60 (expect 202):', pending.status)

  const pending2 = await call('/stock/adjustments', {
    method: 'POST',
    token: admin,
    body: {
      productId: bySku('OFF-3001').id,
      warehouseId: cairoW.id,
      quantity: -12,
      type: 3,
      reference: 'DMG-2213',
      notes: 'كرسي مرتجع من فرع الإسكندرية',
    },
  })
  console.log('adjust -12 (expect 201):', pending2.status)

  /* ---------- a transfer between warehouses ---------- */
  const transfer = await call('/stock/transfers', {
    method: 'POST',
    token: admin,
    body: {
      productId: bySku('STA-1002').id,
      fromWarehouseId: alexW.id,
      toWarehouseId: cairoW.id,
      quantity: 20,
      notes: 'تغذية مخزن القاهرة',
    },
  })
  console.log('transfer:', transfer.status)

  /* ---------- Nadia decides one of the pending requests ---------- */
  const nadiaToken = await login(APPROVER_EMAIL, APPROVER_PASSWORD)
  const approvals = (await call('/approvals?status=Pending&pageSize=20', { token: nadiaToken })).data.items
  console.log('pending approvals:', approvals.length)
  for (const a of approvals) {
    const payload = a.payloadJson ? JSON.parse(a.payloadJson) : {}
    const isBig = Math.abs(Number(payload.Quantity ?? payload.quantity ?? 0)) >= 60
    const decision = await call(`/approvals/${a.id}/${isBig ? 'approve' : 'reject'}`, {
      method: 'POST',
      token: nadiaToken,
      body: { comments: isBig ? 'تم التحقق من تقرير التلف' : 'الكمية لا تستدعي خصمًا، راجع الجرد' },
    })
    console.log('decision', isBig ? 'approve' : 'reject', decision.status)
  }

  /* ---------- one request left waiting, raised by Nadia ---------- */
  const waiting = await call('/stock/adjustments', {
    method: 'POST',
    token: nadiaToken,
    body: {
      productId: bySku('STA-1002').id,
      warehouseId: cairoW.id,
      quantity: -70,
      type: 3,
      reference: 'DMG-2214',
      notes: 'شاشة مكسورة في المعرض',
    },
  })
  console.log('waiting approval:', waiting.status)

  /* ---------- an order with a discount that needs sign-off ---------- */
  const discountOrder = await call('/orders', {
    method: 'POST',
    token: nadiaToken,
    body: {
      customerId: customers[0].id,
      branchId: cairo.id,
      warehouseId: cairoW.id,
      items: [{ productId: bySku('OFF-3002').id, quantity: 3 }],
      discount: Math.round(bySku('OFF-3002').unitPrice * 3 * 0.15),
      tax: 0,
      notes: 'عرض خاص لعميل مؤسسي',
    },
  })
  console.log('discount order:', discountOrder.status)

  const summary = await call('/reports/sales-summary', { token: admin })
  console.log('sales summary:', JSON.stringify(summary.data))
  const low = await call('/reports/low-stock?limit=10', { token: admin })
  console.log('low stock lines:', low.data.length)
}

main().catch((e) => {
  console.error('SEED FAILED:', e)
  process.exit(1)
})
