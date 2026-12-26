"""What a follow-up question carries: the earlier questions and answers as Claude saw them, codes only (ADR 0013).

Each follow-up is a new run with its own caps, and this text is all it knows of the earlier ones. It lives in memory
only, and the caller clears it when anyone's consent, name or pseudonym changes.
"""

MAX_HISTORY_CHARS = 12_000
"""About eight exchanges at the writer's 300 words. The oldest go first."""


class Conversation:
    def __init__(self) -> None:
        self._exchanges: list[tuple[str, str]] = []

    def __len__(self) -> int:
        return len(self._exchanges)

    def add(self, question: str, answer: str) -> None:
        """Both exactly as sent to and received from Claude, before any name is put in."""
        self._exchanges.append((question, answer))
        while sum(len(q) + len(a) for q, a in self._exchanges) > MAX_HISTORY_CHARS:
            del self._exchanges[0]

    def clear(self) -> None:
        self._exchanges.clear()

    def prompt(self, question: str) -> str:
        """The first question goes as it is; a follow-up comes after the earlier exchanges."""
        if not self._exchanges:
            return question
        earlier = "\n\n".join(f"Coach: {q}\n\nYou: {a}" for q, a in self._exchanges)
        return f"<earlier_exchanges>\n{earlier}\n</earlier_exchanges>\n\nThe coach's question now: {question}"
