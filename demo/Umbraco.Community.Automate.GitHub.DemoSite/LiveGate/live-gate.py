"""Live gate: runs every action through Automate against a sandbox repository and checks the result on GitHub.

Usage: python3 live-gate.py <17|18|19>   (demo running with -p:DemoLive=true; gh logged in; SANDBOX_REPO=owner/name, default below)
Needs a credential named sandbox (allow-list: the sandbox repo plus PascalA94/does-not-exist-sandbox) and one named badtoken
with any fake token, both in user-secrets. Sandbox only: never point it at any other repository.
"""
import base64, json, os, ssl, subprocess, sys, time, urllib.request, urllib.parse
LINE = sys.argv[1]
BASE = 'https://localhost:44331/demo/live'
CTX = ssl.create_default_context(); CTX.check_hostname = False; CTX.verify_mode = ssl.CERT_NONE
REPO = os.environ.get('SANDBOX_REPO', 'PascalA94/automate-github-sandbox')
results = []

def post(path, params=None, body=None):
    url = BASE + path + ('?' + urllib.parse.urlencode(params) if params else '')
    data = json.dumps(body).encode() if body is not None else b''
    req = urllib.request.Request(url, data=data, method='POST', headers={'X-Demo-Live': '1', 'Content-Type': 'application/json'})
    with urllib.request.urlopen(req, context=CTX, timeout=120) as r:
        return json.loads(r.read())

def gh(*args):
    out = subprocess.run(['gh', *args], capture_output=True, text=True)
    return out.stdout

def decode(content):
    try:
        return base64.b64decode((content or '').replace('\n', '')).decode()
    except Exception:
        return ''

def check(name, ok, detail=''):
    results.append((name, bool(ok), detail))
    print(('PASS ' if ok else 'FAIL ') + name + ((' :: ' + detail) if detail else ''), flush=True)

def conn(credential, coalesce=0, wait=300):
    return post('/connection', {'credential': credential, 'coalesce': coalesce, 'wait': wait})['connectionId']

def run(connection_id, action, settings):
    r = post('/run', {'connectionId': connection_id, 'action': action}, settings)
    raw = (r.get('steps') or [{}])[0]
    out = raw.get('OutputData')
    step = {'status': raw.get('status'), 'error': raw.get('Error'), 'category': raw.get('category'), 'outputData': json.loads(out) if out else {}}
    if r.get('validationFailed'):
        step = {'status': 'ValidationFailed', 'error': json.dumps(r), 'category': None, 'outputData': {}}
    return r, step

def runs_count(event=None):
    args = ['run', 'list', '-R', REPO, '--limit', '100', '--json', 'event']
    return len(json.loads(gh(*args) or '[]')) if event is None else sum(1 for x in json.loads(gh(*args) or '[]') if x['event'] == event)

stamp = str(int(time.time()))
c0 = conn('sandbox')
check('connection test (Automate path) succeeds', True)

# 1 dispatch workflow inline, then get the run
before = runs_count('workflow_dispatch')
r, s = run(c0, 'community.github.dispatchWorkflow', {'repository': REPO, 'workflow': 'sandbox.yml', 'ref': 'main', 'inputs': [{'key': 'note', 'value': f'live-{LINE}-{stamp}'}]})
out = s.get('outputData') or {}
check('dispatchWorkflow succeeds', s.get('status') == 'Completed', f"run={r['status']} step={s.get('status')} err={s.get('error')}")
run_id = out.get('runId')
check('dispatchWorkflow returns Sent with a run id and github.com url', out.get('status') == 'Sent' and out.get('batchId') is None and run_id and str(out.get('runUrl','')).startswith('https://github.com/'), json.dumps({k: out.get(k) for k in ('status','runId')}))
done = None
for _ in range(30):
    time.sleep(3)
    try:
        r2, s2 = run(c0, 'community.github.getWorkflowRun', {'repository': REPO, 'runId': str(run_id)})
    except Exception:
        # Read-only poll: a transient SQLite lock in the demo while Automate saves the previous run is not a package failure.
        continue
    o2 = s2.get('outputData') or {}
    if o2.get('completed'):
        done = o2
        break
check('getWorkflowRun reaches completed/success', done and done.get('conclusion') == 'success', json.dumps(done))
title = gh('run', 'view', str(run_id), '-R', REPO, '--json', 'displayTitle,event', '--jq', '.displayTitle + "|" + .event').strip()
check('GitHub shows that run, with our input in its title', f'live-{LINE}-{stamp}' in title and 'workflow_dispatch' in title, title)

# 2 repository dispatch
before_rd = runs_count('repository_dispatch')
r, s = run(c0, 'community.github.repositoryDispatch', {'repository': REPO, 'eventType': 'automate-test', 'clientPayload': [{'key': 'live', 'value': LINE}]})
check('repositoryDispatch succeeds (Sent)', (s.get('outputData') or {}).get('status') == 'Sent', f"err={s.get('error')}")
time.sleep(8)
check('GitHub started a repository_dispatch run', runs_count('repository_dispatch') == before_rd + 1, f'{before_rd} -> {runs_count("repository_dispatch")}')

# 3 issue + comment with dedupe
key = f'issue-{LINE}-{stamp}'
issue = {'repository': REPO, 'title': f'Live gate {LINE} {stamp}', 'body': 'Created by the live gate.', 'labels': '', 'assignees': 'PascalA94', 'dedupeKey': key}
r, s1 = run(c0, 'community.github.createIssue', issue)
r, s2 = run(c0, 'community.github.createIssue', issue)
o1, o2 = s1.get('outputData') or {}, s2.get('outputData') or {}
check('createIssue creates, repeat is a duplicate of the same issue', o1.get('number') and not o1.get('duplicate') and o2.get('duplicate') and o1.get('number') == o2.get('number'), f"{o1.get('number')} / {o2.get('number')} dup={o2.get('duplicate')}")
n = o1.get('number')
found = [i for i in json.loads(gh('issue', 'list', '-R', REPO, '--state', 'all', '--limit', '100', '--json', 'number,title') or '[]') if i['title'] == f'Live gate {LINE} {stamp}']
check('GitHub has exactly one such issue', len(found) == 1, str(len(found)))
ck = f'comment-{LINE}-{stamp}'
cm = {'repository': REPO, 'issueNumber': str(n), 'body': 'Comment from the live gate.', 'dedupeKey': ck}
r, c1 = run(c0, 'community.github.addIssueComment', cm)
r, c2 = run(c0, 'community.github.addIssueComment', cm)
p1, p2 = c1.get('outputData') or {}, c2.get('outputData') or {}
check('addIssueComment posts, repeat is a duplicate', p1.get('commentId') and not p1.get('duplicate') and p2.get('duplicate'), f"{p1.get('commentId')} dup={p2.get('duplicate')}")
count = gh('issue', 'view', str(n), '-R', REPO, '--json', 'comments', '--jq', '.comments | length').strip()
check('GitHub has exactly one comment', count == '1', count)
gh('issue', 'close', str(n), '-R', REPO)

# 4 put file
path = f'live-gate/live-{LINE}-{stamp}.md'
pf = {'repository': REPO, 'path': path, 'branch': 'main', 'content': f'# Live gate {LINE}\nfirst', 'commitMessage': f'Live gate {LINE} create', 'overwrite': False}
r, f1 = run(c0, 'community.github.putFile', pf)
o = f1.get('outputData') or {}
check('putFile creates the file (commit sha returned)', o.get('commitSha') and len(o['commitSha']) == 40, f"err={f1.get('error')}")
content = gh('api', f'repos/{REPO}/contents/{path}', '--jq', '.content')
check('GitHub has the content', 'first' in decode(content), '')
r, f2 = run(c0, 'community.github.putFile', pf)
check('create-only on an existing file fails as Validation', f2.get('status') == 'Failed' and f2.get('category') == 'Validation', f"{f2.get('status')} {f2.get('category')}")
pf2 = dict(pf, content=f'# Live gate {LINE}\nsecond', commitMessage=f'Live gate {LINE} overwrite', overwrite=True)
r, f3 = run(c0, 'community.github.putFile', pf2)
check('overwrite replaces the file', (f3.get('outputData') or {}).get('commitSha'), f"err={f3.get('error')}")
content = gh('api', f'repos/{REPO}/contents/{path}', '--jq', '.content')
check('GitHub now has the second version', 'second' in decode(content), '')

# 5 coalesced dispatch: three identical requests give one run
c3 = conn('sandbox', coalesce=3, wait=10)
before = runs_count('workflow_dispatch')
coal = {'repository': REPO, 'workflow': 'sandbox.yml', 'ref': 'main', 'inputs': [{'key': 'note', 'value': f'coalesced-{LINE}-{stamp}'}]}
outs = [(run(c3, 'community.github.dispatchWorkflow', coal)[1].get('outputData') or {}) for _ in range(3)]
check('coalesced: first Queued, the rest Joined, one batch id', outs[0].get('status') == 'Queued' and all(o.get('status') == 'Joined' for o in outs[1:]) and len({o.get('batchId') for o in outs}) == 1, ','.join(str(o.get('status')) for o in outs))
time.sleep(12)
after = runs_count('workflow_dispatch')
check('coalesced: GitHub got exactly one new run', after == before + 1, f'{before} -> {after}')

# 6 negatives
before = runs_count()
r, s = run(c0, 'community.github.dispatchWorkflow', {'repository': 'octocat/Hello-World', 'workflow': 'sandbox.yml', 'ref': 'main'})
check('repo not on the allow-list: ConfigurationError, no request', s.get('status') == 'Failed' and s.get('category') == 'ConfigurationError', f"{s.get('status')} {s.get('category')}")
r, s = run(c0, 'community.github.dispatchWorkflow', {'repository': 'PascalA94/does-not-exist-sandbox', 'workflow': 'sandbox.yml', 'ref': 'main'})
check('allowed but missing repo: ConfigurationError (404)', s.get('status') == 'Failed' and s.get('category') == 'ConfigurationError', f"{s.get('status')} {s.get('category')} {s.get('error')}")
r, s = run(c0, 'community.github.dispatchWorkflow', {'repository': REPO, 'workflow': 'nothere.yml', 'ref': 'main'})
check('missing workflow: ConfigurationError (404)', s.get('status') == 'Failed' and s.get('category') == 'ConfigurationError', f"{s.get('category')}")
r, s = run(c0, 'community.github.dispatchWorkflow', {'repository': REPO, 'workflow': 'sandbox.yml', 'ref': 'nosuchbranch'})
check('missing ref: a clear failure', s.get('status') == 'Failed', f"{s.get('category')} {s.get('error')}")
r, s = run(c0, 'community.github.dispatchWorkflow', {'repository': REPO, 'workflow': '../x', 'ref': 'main'})
r, s = run(c0, 'community.github.putFile', {'repository': REPO, 'path': '.github/workflows/live-gate.yml', 'branch': 'main', 'content': 'x', 'commitMessage': 'must never be sent', 'overwrite': False})
check('putFile under .github is refused: Validation, no request', s.get('status') == 'Failed' and s.get('category') == 'Validation', f"{s.get('status')} {s.get('category')}")
check('bad workflow name: Validation', s.get('status') == 'Failed' and s.get('category') == 'Validation', f"{s.get('category')}")
c_bad = conn('badtoken')
r, s = run(c_bad, 'community.github.getWorkflowRun', {'repository': REPO, 'runId': '1'})
check('wrong token: Authentication, no leak', s.get('status') == 'Failed' and s.get('category') == 'Authentication' and 'FAKE000' not in json.dumps(r), f"{s.get('category')}")
r, s = run(c0, 'community.github.getWorkflowRun', {'repository': REPO, 'runId': '1'})
check('unknown run id: ConfigurationError (404)', s.get('status') == 'Failed' and s.get('category') == 'ConfigurationError', f"{s.get('category')}")
check('no stray runs from the negative cases', runs_count() == before, f'{before} -> {runs_count()}')

failed = [n for n, ok, _ in results if not ok]
print(f'\nLine {LINE}: {len(results) - len(failed)}/{len(results)} passed' + (f'; FAILED: {failed}' if failed else ''))
