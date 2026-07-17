# Tasks (Planner)

Use the WorkIQ **entity tools** for task/follow-up requests whose data lives in
Microsoft 365 — **not** the CLI's local task files, the session SQL `todos` table, or any
other on-disk task tracker. If the user says "add a task", "remind me to…", "follow up
with…", "mark … done", or "list my tasks", that is M365 data: route it to WorkIQ.

> **⚠️ Do not fall back to local/builtin task storage.** Creating a markdown file or
> inserting into a local database does **not** satisfy an M365 task request and is not
> recoverable by the user in Planner. If a WorkIQ task call fails, report the
> failure — do not silently substitute local storage.

## Planner — canonical paths

| Operation                | Tool            | Path                                                      |
| ------------------------ | --------------- | --------------------------------------------------------- |
| List my plans            | `fetch`         | `/me/planner/plans`                                       |
| List tasks in a plan     | `fetch`         | `/planner/plans/{planId}/tasks`                           |
| Rename a plan            | `update_entity` | `/planner/plans/{planId}`                                 |
| Create a task            | `create_entity` | parentUrl `/planner/tasks` (`jsonBody` includes `planId`) |
| Update / complete a task | `update_entity` | `/planner/tasks/{taskId}`                                 |
| Delete a task            | `delete_entity` | `/planner/tasks/{taskId}`                                 |

Planner task body fields: `planId`, `title`, `bucketId`, `assignments`, `dueDateTime`,
`percentComplete` (`0` = not started, `50` = in progress, `100` = complete).

### Create a new plan

A basic Planner plan must use a container that identifies a Microsoft 365 group. The signed-in
user's object ID is not a valid group `containerId`, even when that user can create plans in the
Planner website.

1. Resolve candidate container groups with `/me/joinedTeams?$select=id,displayName,description` or
   the user's joined groups. Do not pass `$top` to `/me/joinedTeams`.
2. If the user named a team/group, match it and use that group's `id`. If the request does not
   identify a group and there is no unambiguous relevant group, ask the user to choose one.
3. Run `get_schema` once for create on `/planner/plans` if the request shape is not already known.
4. Call `create_entity` with parentUrl `/planner/plans` and `jsonBody` containing the plan `title`
   plus `container` with the Microsoft 365 group ID as `containerId` and `type` set to `group`.
   Do not send the deprecated `owner` property.
5. Use the returned plan `id` when creating tasks on `/planner/tasks`.

An empty `/me/planner/plans` result means no plans were returned; it does not prove that Planner
is unlicensed or that plan creation is forbidden. If creation fails, report the exact response.
Do not infer a licensing issue from a generic 403 because an invalid container, group membership,
policy, or delegated permission can produce a similar response.

### Rename a plan

Planner supports changing a plan title with `update_entity`. Resolve the plan first so the update
uses its real `id` and latest `@odata.etag`. Fetch plans with
`/me/planner/plans?$select=id,title,container`; each plan's top-level `@odata.etag` is returned
automatically even though it is omitted from `$select`. `@odata.etag` is an OData annotation, not
a selectable property, so never add it to `$select` or `$expand`. Then call:

```json
{
  "entityUrl": "/planner/plans/{planId}",
  "jsonBody": { "title": "next week" },
  "headers": { "If-Match": "{etag from fetch}" }
}
```

This request shape is known, so do not call `get_schema` before renaming. A schema lookup may be
policy-blocked even when the entity operation can be attempted; schema failure is not the rename
result. Report success only from the `update_entity` response.

- **Find the plan before using `ask` (required for named-plan requests):**
  1. Fetch owned plans with `/me/planner/plans?$select=id,title,container`.
  2. Search that full result locally for the requested title or keywords. Do not stop after the
     first page if the response includes `@odata.nextLink`.
  3. If the plan is not in `/me/planner/plans`, resolve likely backing groups before using `ask`.
     Fetch `/me/joinedTeams?$select=id,displayName,description` to get group IDs for Teams the
     user has joined, guess likely team/group names, then fetch
     `/groups/{group-id}/planner/plans?$select=id,title,container` to get the plan ID. Do not pass
     `$top` to `/me/joinedTeams`.
  4. If `/me/joinedTeams` misses, use known group IDs when provided or fetch the user's joined
     groups and then fetch `/groups/{group-id}/planner/plans?$select=id,title,container`.
  5. If you have a group ID but not the group-plans path, use the generic collection's required
     legacy owner filter: `/planner/plans?$filter=owner eq '{GroupId}'&$select=id,title,container`.
  6. Only use `ask` after the structured `/me/planner/plans`, assigned-task `planId`, group-backed
     `/groups/{group-id}/planner/plans`, and filtered `/planner/plans` lookup paths are
     exhausted, unavailable, or policy-blocked.
- **Private tasks and "Assigned to me" tasks:** use `/me/planner/tasks`.
- **Enforce filtering on Planner collection GETs:**
  - `GET /planner/plans` requires the legacy `$filter=owner eq '{GroupId}'` syntax.
  - `GET /planner/tasks` requires a `$filter` containing `planId`.
- **Forbidden create plans/tasks paths:** Do not use `create_entity`, `update_entity`, or `delete_entity` for the following paths:
  - /me/planner/plans
  - /me/planner/tasks
  - /users/{user-id}/planner/plans
  - /users/{user-id}/planner/tasks
  - /groups/{group-id}/planner/plans

- **Mark a Planner task done:** `update_entity` with `{"percentComplete":100}`.
- **Planner gotcha:** `update_entity` / `delete_entity` on Planner resources
  require the current `@odata.etag` (an `If-Match` precondition). Fetch the plan or task first to
  read the automatically returned top-level etag; do not request `@odata.etag` in `$select` or
  `$expand`. If a Planner write returns a `412`/precondition error, re-fetch and retry.

## Resolve-then-act (do not loop)

1. Resolve a Planner task with `fetch` and match by `title`. Resolve a Planner plan with
   `/me/planner/plans` first, then `/groups/{group-id}/planner/plans` when needed.
2. If the fetch does not find it, try **one** `ask` to locate it semantically.
3. If still not found, **stop and report "not found"** — do not fire 10+ more `fetch`/`search_paths`/`ask` calls.
4. Once you have the id, call the mutation (`create_entity` / `update_entity` / `delete_entity`).

## Examples

### Create a Planner task

```json
{
  "parentUrl": "/planner/tasks",
  "jsonBody": "{\"planId\":\"{planId}\",\"title\":\"Follow up with finance\"}"
}
```

### Mark a Planner task complete

```json
{
  "entityUrl": "/planner/tasks/{taskId}",
  "jsonBody": "{\"percentComplete\":100}"
}
```
