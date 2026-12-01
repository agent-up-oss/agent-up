---
title: Task Source
---

# Task Source

<DocWhat>
HTTP routes owned by the Task Source slice.
</DocWhat>

<DocContract label="Prefix">/api/task-source</DocContract>

| Method | Path | Operation |
|---|---|---|
| `DELETE` | `/api/task-source` | Clear |
| `GET` | `/api/task-source` | Get |
| `PUT` | `/api/task-source` | Set |
| `DELETE` | `/api/task-source/{workspaceId}` | Forget |
| `GET` | `/api/task-source/comments` | Comments |
| `GET` | `/api/task-source/epics` | Epics |
| `GET` | `/api/task-source/epics/{epicNumber}/tickets` | Tickets |
| `GET` | `/api/task-source/issues` | Issues |
| `GET` | `/api/task-source/pulls` | Pulls |
| `GET` | `/api/task-source/repositories` | Repositories |
