import { useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { Pencil, Trash2 } from 'lucide-react'
import { api } from '../lib/api'
import { useI18n } from '../lib/i18n'
import { ConfirmDialog, useToast } from './primitives'

export type DeleteTarget = { id: string; name: string }

/**
 * Delete with a confirmation step and the API's own refusal on screen.
 * The server decides what may be removed (a customer with orders, a branch with
 * warehouses); when it says no, the dialog stays open with its message.
 */
export function useDeleteGuard({
  path,
  invalidate,
  successMessage,
}: {
  path: string
  invalidate: string[][]
  successMessage: string
}) {
  const qc = useQueryClient()
  const toast = useToast()
  const { t } = useI18n()
  const [target, setTarget] = useState<DeleteTarget | null>(null)
  const [error, setError] = useState<string | null>(null)

  const remove = useMutation({
    mutationFn: (id: string) => api.del(`${path}/${id}`),
    onSuccess: () => {
      toast(successMessage)
      setTarget(null)
      setError(null)
      for (const key of invalidate) qc.invalidateQueries({ queryKey: key })
    },
    onError: (e: Error) => setError(e.message),
  })

  const request = (next: DeleteTarget) => {
    setError(null)
    setTarget(next)
  }

  const close = () => {
    if (remove.isPending) return
    setTarget(null)
    setError(null)
  }

  const dialog = (
    <ConfirmDialog
      open={!!target}
      title={t('common.deleteTitle', { name: target?.name ?? '' })}
      body={t('common.deleteBody')}
      confirmLabel={t('common.delete')}
      cancelLabel={t('common.cancel')}
      busy={remove.isPending}
      error={error}
      onConfirm={() => {
        if (target) remove.mutate(target.id)
      }}
      onClose={close}
    />
  )

  return { request, dialog, busy: remove.isPending }
}

/** Pencil and bin, sized for a table row. The click does not open the row. */
export function RowActions({
  onEdit,
  onDelete,
  editLabel,
  deleteLabel,
}: {
  onEdit?: () => void
  onDelete?: () => void
  editLabel: string
  deleteLabel: string
}) {
  return (
    <div className="row gap-1" style={{ justifyContent: 'flex-end' }}>
      {onEdit ? (
        <button
          className="btn btn--ghost btn--sm btn--icon"
          aria-label={editLabel}
          title={editLabel}
          onClick={(e) => {
            e.stopPropagation()
            onEdit()
          }}
        >
          <Pencil />
        </button>
      ) : null}
      {onDelete ? (
        <button
          className="btn btn--ghost btn--sm btn--icon"
          aria-label={deleteLabel}
          title={deleteLabel}
          onClick={(e) => {
            e.stopPropagation()
            onDelete()
          }}
        >
          <Trash2 />
        </button>
      ) : null}
    </div>
  )
}
