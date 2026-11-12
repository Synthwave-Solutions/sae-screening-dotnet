"""Safe SharePoint paths and names (review finding 13).

A folder or file name never contains a path separator or a dot segment, so a file name from a Monday item
("../../Other Site/x.docx") or a site name with "/" (an erf or portion number) cannot reach another folder; a path
with "." or ".." or empty segments is refused before any check or call. Same rules as SharePointPaths.cs.
"""
import re

_FORBIDDEN = re.compile(r'[\\/:*?"<>|#%\x00-\x1f]')


def safe_name(name: str | None) -> str:
    s = _FORBIDDEN.sub("-", name or "").strip().strip(".").strip()
    return s or "unnamed"


def checked(path: str) -> str:
    p = (path or "").replace("\\", "/").strip("/")
    if any(seg in (".", "..") or not seg.strip() for seg in p.split("/")):
        raise ValueError(f"unsafe SharePoint path: {path}")
    return p


def is_safe(path: str) -> bool:
    try:
        checked(path)
        return True
    except ValueError:
        return False
