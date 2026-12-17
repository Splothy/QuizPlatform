import Icon from '../../../shared/components/Icon'
import { useCountdown } from '../hooks/useCountdown'

type Props = { deadline: number; onTimeout: () => void }

export default function QuizTimer({ deadline, onTimeout }: Props) {
  const seconds = useCountdown(deadline, onTimeout)
  return (
    <span role="timer" className="game-clock">
      <Icon name="timer" />
      {seconds} с
    </span>
  )
}
