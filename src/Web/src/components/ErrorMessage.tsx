export function ErrorMessage({ message, onRetry }: { message: string; onRetry?: () => void }) {
  return (
    <div role="alert" className="error">
      <p>{message}</p>
      {onRetry && <button type="button" onClick={onRetry}>Tekrar dene</button>}
    </div>
  )
}
