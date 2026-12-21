/* The branches on a real map.

   Leaflet with OpenStreetMap tiles: no key, no account, no billing. The map is
   interactive (drag, zoom, marker click) and it is never the only way to read a
   branch - the cards beside it carry the same facts, which is also what a phone
   falls back to when the map is short. A branch with no coordinates gets no
   marker rather than a pin in the Atlantic. */

import { useEffect, useRef } from 'react'
import L from 'leaflet'
import 'leaflet/dist/leaflet.css'
import type { Branch } from '../lib/types'

/** The point the server says a branch has, or null. The API decides this with
    hasCoordinates, so the map never invents a location from a partial pair. */
export const branchPoint = (b: Branch): [number, number] | null => {
  const p = b.profile
  if (!p?.hasCoordinates) return null
  if (typeof p.latitude !== 'number' || typeof p.longitude !== 'number') return null
  if (!Number.isFinite(p.latitude) || !Number.isFinite(p.longitude)) return null
  return [p.latitude, p.longitude]
}

const hasPoint = (b: Branch) => branchPoint(b) !== null

export function BranchMap({
  branches,
  selectedId,
  onSelect,
  emptyLabel,
}: {
  branches: Branch[]
  selectedId: string | null
  onSelect: (id: string) => void
  emptyLabel: string
}) {
  const host = useRef<HTMLDivElement>(null)
  const map = useRef<L.Map | null>(null)
  const markers = useRef(new Map<string, L.CircleMarker>())
  const selectRef = useRef(onSelect)
  selectRef.current = onSelect

  useEffect(() => {
    if (!host.current || map.current) return
    const m = L.map(host.current, { scrollWheelZoom: false, zoomControl: true }).setView([26.82, 30.8], 6)
    L.tileLayer('https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png', {
      maxZoom: 19,
      attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a>',
    }).addTo(m)
    map.current = m
    return () => {
      m.remove()
      map.current = null
      markers.current.clear()
    }
  }, [])

  useEffect(() => {
    const m = map.current
    if (!m) return
    markers.current.forEach((marker) => marker.remove())
    markers.current.clear()
    const points: L.LatLngExpression[] = []
    for (const branch of branches) {
      if (!hasPoint(branch)) continue
      const marker = L.circleMarker(branchPoint(branch) as [number, number], {
        radius: 9,
        color: '#ffffff',
        weight: 2,
        fillColor: '#14251B',
        fillOpacity: 1,
      })
        .addTo(m)
        .bindTooltip(branch.name, { direction: 'top' })
      marker.on('click', () => selectRef.current(branch.id))
      markers.current.set(branch.id, marker)
      points.push(branchPoint(branch) as [number, number])
    }
    if (points.length > 0) m.fitBounds(L.latLngBounds(points).pad(0.3), { maxZoom: 13 })
  }, [branches])

  useEffect(() => {
    markers.current.forEach((marker, id) => {
      marker.setStyle({ fillColor: id === selectedId ? '#B9E06A' : '#14251B' })
    })
    const chosen = selectedId ? markers.current.get(selectedId) : null
    if (chosen && map.current) map.current.panTo(chosen.getLatLng())
  }, [selectedId])

  const none = branches.every((b) => !hasPoint(b))

  return (
    <div className="branchmap-wrap">
      <div className="branchmap" ref={host} />
      {none ? (
        <div className="branchmap__empty">
          <span>{emptyLabel}</span>
        </div>
      ) : null}
    </div>
  )
}
