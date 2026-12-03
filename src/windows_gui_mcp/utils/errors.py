"""Typed errors for the MCP layer."""

from __future__ import annotations


class GUIError(Exception):
    """Base class for all GUI automation errors."""


class WindowNotFound(GUIError):
    pass


class ElementNotFound(GUIError):
    pass


class VerifyFailed(GUIError):
    """Raised when an action's post-condition cannot be verified."""


class BackendUnavailable(GUIError):
    pass


class OCRUnavailable(GUIError):
    pass


class CoordinateClickRejected(GUIError):
    """Raised when caller asked for coordinate click without exhausting fallbacks."""


class UserBusy(GUIError):
    """Raised when the human is using the mouse/keyboard right now.

    Automation never competes with a real person: the action is abandoned so the
    caller can retry once the user goes idle again.
    """

    def __init__(self, message: str, retry_after_ms: int = 1500) -> None:
        super().__init__(message)
        self.retry_after_ms = retry_after_ms
