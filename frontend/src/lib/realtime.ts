/* Live updates over the API's SignalR hub.

   Two kinds of push arrive on the one socket the app keeps open:

   - ReceiveNotification: "something changed" with no detail. The affected
     queries refetch from the API, which keeps one source of truth.
   - OrderChanged: the order itself, in the payload. The row on the list and
     an open order view are patched from it, so neither needs a timer. A
     dropped socket costs freshness, never correctness: React Query still
     refetches on focus, and every screen can be reloaded by hand. */

import { useEffect } from 'react'
import { useQueryClient, type Query } from '@tanstack/react-query'
import { HubConnectionBuilder, LogLevel } from '@microsoft/signalr'
import { API_BASE, getSession } from './api'
import type { Order } from './types'

/* The hub sits on the API host. With an absolute API base the socket follows
   that host; with the default same-origin base it is the page's own origin, so
   the socket follows whatever address the app is served on. VITE_HUB_URL still
   wins when a deployment keeps the hub somewhere else. */
const HUB_URL = (() => {
  const configured = import.meta.env.VITE_HUB_URL?.trim()
  if (configured) return configured.replace(/\/+$/, '')
  if (/^https?:\/\//i.test(API_BASE)) return new URL('/hubs/notifications', API_BASE).toString()
  return '/hubs/notifications'
})()

/** Queries that can change when someone else touches the data. Order lists and
 *  the order view are not here: they are patched from the OrderChanged payload. */
const LIVE_KEYS: string[][] = [
  ['notifications'],
  ['approvals'],
  ['stock'],
  ['product-stock'],
  ['products'],
  ['reports'],
  ['audit'],
  ['dashboard'],
  ['branches'],
  ['warehouses'],
]

/** What the API sends on OrderChanged (camelCase over the wire). */
export type OrderPush = {
  orderId: string
  orderNumber: string
  status: string
  previousStatus: string | null
  paymentStatus: string
  subTotal: number
  discount: number
  tax: number
  total: number
  paidAmount: number
  branchId: string
  customerId: string
  customerName: string | null
  change: 'created' | 'status' | 'updated' | 'deleted' | 'payment'
  reasonCode: string
  details: Record<string, string | null>
  occurredAtUtc: string
}

const isList = (q: Query) => q.queryKey[0] === 'orders' && q.queryKey[1] === 'list'

export function useRealtime() {
  const qc = useQueryClient()

  useEffect(() => {
    if (!getSession()?.accessToken) return

    const connection = new HubConnectionBuilder()
      .withUrl(HUB_URL, { accessTokenFactory: () => getSession()?.accessToken ?? '' })
      .withAutomaticReconnect()
      .configureLogging(LogLevel.None)
      .build()

    connection.on('ReceiveNotification', () => {
      for (const key of LIVE_KEYS) qc.invalidateQueries({ queryKey: key })
    })

    connection.on('OrderChanged', (push: OrderPush) => {
      if (!push?.orderId) return
      // The payload's branchId is not needed to keep another branch's order off
      // this screen: a list only ever patches rows it already holds, and an open
      // view matches on the order's own id, so a push never adds a row.

      // The open order view: patch the fields the push carries, keep the rest
      // (lines, names, timestamps) as the server sent them.
      qc.setQueryData<Order>(['order', push.orderId], (old) =>
        old
          ? {
              ...old,
              status: push.status,
              paymentStatus: push.paymentStatus,
              subTotal: push.subTotal,
              discount: push.discount,
              tax: push.tax,
              total: push.total,
              paidAmount: push.paidAmount,
              customerName: push.customerName ?? old.customerName,
            }
          : old,
      )
      // A deleted order no longer has a document to show: let the view re-read
      // it and land on its not-found state instead of keeping a dead copy.
      if (push.change === 'deleted') qc.invalidateQueries({ queryKey: ['order', push.orderId], exact: true })
      if (push.change === 'payment') qc.invalidateQueries({ queryKey: ['order-payments', push.orderId] })

      // Every order list on screen. A row this list already holds is patched in
      // place; a row it does not hold is left alone, because a new order may not
      // belong on the current page, filter or search.
      for (const query of qc.getQueryCache().findAll({ queryKey: ['orders'] })) {
        if (!isList(query)) continue
        const key = query.queryKey
        if (push.change === 'created') {
          qc.invalidateQueries({ queryKey: key, exact: true })
          continue
        }
        qc.setQueryData(key, (old: unknown) => {
          const page = old as { items: Order[]; totalCount: number } | undefined
          if (!page?.items) return old
          if (push.change === 'deleted') {
            const gone = page.items.some((o) => o.id === push.orderId)
            return gone
              ? { ...page, items: page.items.filter((o) => o.id !== push.orderId), totalCount: Math.max(0, page.totalCount - 1) }
              : old
          }
          return {
            ...page,
            items: page.items.map((o) =>
              o.id === push.orderId
                ? {
                    ...o,
                    status: push.status,
                    paymentStatus: push.paymentStatus,
                    subTotal: push.subTotal,
                    discount: push.discount,
                    tax: push.tax,
                    total: push.total,
                    paidAmount: push.paidAmount,
                    customerName: push.customerName ?? o.customerName,
                  }
                : o,
            ),
          }
        })
      }

      // Totals on the dashboard and the reports read the same orders.
      if (push.change !== 'status') {
        qc.invalidateQueries({ queryKey: ['dashboard'] })
      }
    })

    let disposed = false
    connection.start().catch(() => {
      // No socket: the app keeps its normal refetch behaviour. Nothing to show her.
      if (!disposed) return
    })

    return () => {
      disposed = true
      connection.stop().catch(() => {})
    }
  }, [qc])
}
