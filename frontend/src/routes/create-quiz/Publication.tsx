import { useState } from 'react'
import { useQuery, useMutation } from '@tanstack/react-query'
import { z } from 'zod'
import { HttpError } from '../../shared/api/httpClient'
import { quizQuery } from '../../shared/api/quizzesApi'
import RequestError from '../../shared/components/RequestError'
import Dialog from '../../shared/components/Dialog'
import { useAccount } from '../account/useAccount'
import PublishFields from '../library/PublishFields'
import {
  previewQuery,
  publish,
  libraryError,
  useRefreshLibrary,
  type Visibility,
} from '../library/libraryApi'
import type { Draft } from './quizSchema'
import { Issues } from './Preview'

type Props = {
  draft: Draft
  jump: (key: string) => void
  close: () => void
  done: (result: Draft) => void
  onConflict: () => void
}
const published = z.object({ revision: z.int(), versionId: z.guid() })
export default function Publication(props: Props) {
  const { user } = useAccount()
  const { draft } = props
  const card = useQuery({
    ...quizQuery(draft.id, user.id),
    enabled: !!draft.publishedId,
    staleTime: 0,
    refetchOnWindowFocus: false,
  })
  const check = useQuery(previewQuery(user.id, draft.id))
  if (
    !check.data ||
    check.error ||
    Object.keys(check.data.errors).length ||
    check.data.revision !== draft.revision
  ) {
    return (
      <Dialog title="Перевірка квізу" onDismiss={props.close}>
        {check.error ? (
          <RequestError
            error={check.error}
            onRetry={() => void check.refetch()}
          />
        ) : !check.data ? (
          <p>Перевіряємо запитання…</p>
        ) : check.data.revision !== draft.revision ? (
          <button className="button secondary" onClick={props.onConflict}>
            Чернетка змінилася. Вибрати версію
          </button>
        ) : (
          <div className="dialog-form">
            <p>Виправ помилки перед публікацією.</p>
            <Issues errors={check.data.errors} jump={props.jump} />
          </div>
        )}
      </Dialog>
    )
  }
  if (!draft.publishedId)
    return <Form {...props} initial="private" allowCopy={false} />
  if (card.data && !card.error && !card.isFetching)
    return (
      <Form
        {...props}
        initial={card.data.visibility}
        allowCopy={card.data.allowCopy}
      />
    )
  return (
    <Dialog title="Публікація" onDismiss={props.close}>
      {card.error ? (
        <RequestError error={card.error} onRetry={() => void card.refetch()} />
      ) : (
        <p>Перевіряємо поточний доступ…</p>
      )}
    </Dialog>
  )
}
function Form({
  draft,
  jump,
  close,
  done,
  onConflict,
  initial,
  allowCopy,
}: Props & { initial: Visibility; allowCopy: boolean }) {
  const refresh = useRefreshLibrary()
  const [visibility, setVisibility] = useState(initial)
  const mutation = useMutation({
    gcTime: 0,
    mutationFn: async (data: FormData) =>
      published.parse(
        await publish(draft, visibility, data.has('copy'), data.has('confirm')),
      ),
    onSuccess: (result) => {
      done({
        ...draft,
        revision: result.revision,
        publishedId: result.versionId,
      })
      void refresh(draft.id)
    },
    onError: (e) => {
      if (
        e instanceof HttpError &&
        e.status === 409 &&
        e.problem.title === 'Save the latest draft first.'
      )
        onConflict()
    },
  })
  const issues =
    mutation.error instanceof HttpError
      ? mutation.error.problem.errors
      : undefined
  return (
    <Dialog
      title="Публікація"
      onDismiss={() => {
        if (!mutation.isPending) close()
      }}
    >
      <div className="dialog-form shelf-dialog">
        <strong>{draft.document.title}</strong>
        {draft.publishedId && (
          <p>Оновиться цей самий квіз. Розпочаті ігри збережуть свою версію.</p>
        )}
        {issues ? (
          <Issues errors={issues} jump={jump} />
        ) : (
          mutation.error && <p role="alert">{libraryError(mutation.error)}</p>
        )}
        <form
          onSubmit={(e) => {
            e.preventDefault()
            if (!mutation.isPending)
              mutation.mutate(new FormData(e.currentTarget))
          }}
        >
          <fieldset disabled={mutation.isPending} className="dialog-form">
            <PublishFields
              visibility={visibility}
              setVisibility={setVisibility}
              allowCopy={allowCopy}
            />
            <button className="button primary">
              {mutation.isPending ? 'Публікація…' : 'Зберегти публікацію'}
            </button>
          </fieldset>
        </form>
      </div>
    </Dialog>
  )
}
