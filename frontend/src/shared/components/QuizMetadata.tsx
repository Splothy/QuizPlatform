import Icon from './Icon'

const plurals = new Intl.PluralRules('uk')

type Props = { count: number; seconds: number | null }

export default function QuizMetadata({ count, seconds }: Props) {
  return (
    <span className="metadata">
      <span>
        <Icon name="cards" />
        {count} {plurals.select(count) === 'many' ? 'питань' : 'питання'}
      </span>
      <span>
        <Icon name="timer" />
        {seconds === null ? 'Без таймера' : Math.ceil(seconds / 60) + ' хв'}
      </span>
    </span>
  )
}
