import assert from 'node:assert/strict';
import { mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { test } from 'node:test';
import {
  compareVersions,
  createTokenProvider,
  evaluateStoreSubmissionGate,
  mergeSubmissionPayload,
  pollCommitStatus,
  readStoreProductId,
  redactSensitiveText,
  resolveBuildReason,
  submitToMicrosoftStore,
  uploadZipToBlobSas,
  writeZipFile,
} from './Submit-MicrosoftStore.mjs';

function makeJsonResponse(body, status = 200) {
  return {
    ok: status >= 200 && status < 300,
    status,
    async json() { return body; },
    async text() { return typeof body === 'string' ? body : JSON.stringify(body); },
  };
}

test('evaluateStoreSubmissionGate enforces release-intent rules', () => {
  assert.deepEqual(
    evaluateStoreSubmissionGate({ buildReason: 'PullRequest', sourceBranch: 'refs/tags/v1.0.0', isPrerelease: false, isLatestStable: true, submitToStore: true }),
    { shouldSubmit: false, reason: 'pull-request' },
  );
  assert.deepEqual(
    evaluateStoreSubmissionGate({ buildReason: 'IndividualCI', sourceBranch: 'refs/heads/main', isPrerelease: false, isLatestStable: true, submitToStore: false }),
    { shouldSubmit: false, reason: 'not-a-release-tag' },
  );
  assert.deepEqual(
    evaluateStoreSubmissionGate({ buildReason: 'IndividualCI', sourceBranch: 'refs/tags/v1.1.0-beta.1', isPrerelease: true, isLatestStable: true, submitToStore: false }),
    { shouldSubmit: false, reason: 'prerelease-tag' },
  );
  assert.deepEqual(
    evaluateStoreSubmissionGate({ buildReason: 'IndividualCI', sourceBranch: 'refs/tags/v1.0.0', isPrerelease: false, isLatestStable: false, submitToStore: false }),
    { shouldSubmit: false, reason: 'historical-stable-tag' },
  );
  assert.deepEqual(
    evaluateStoreSubmissionGate({ buildReason: 'IndividualCI', sourceBranch: 'refs/tags/v1.2.0', isPrerelease: false, isLatestStable: true, submitToStore: false }),
    { shouldSubmit: true, reason: 'latest-stable-tag-push' },
  );
  assert.deepEqual(
    evaluateStoreSubmissionGate({ buildReason: 'Manual', sourceBranch: 'refs/heads/main', isPrerelease: false, isLatestStable: false, submitToStore: false }),
    { shouldSubmit: false, reason: 'manual-run-opt-in-required' },
  );
  assert.deepEqual(
    evaluateStoreSubmissionGate({ buildReason: 'Manual', sourceBranch: 'refs/heads/main', isPrerelease: false, isLatestStable: false, submitToStore: true }),
    { shouldSubmit: true, reason: 'manual-explicit-submit' },
  );
  assert.equal(resolveBuildReason({ GITHUB_EVENT_NAME: 'push' }), 'IndividualCI');
  assert.equal(resolveBuildReason({ GITHUB_EVENT_NAME: 'workflow_dispatch' }), 'Manual');
  assert.equal(resolveBuildReason({ GITHUB_EVENT_NAME: 'pull_request' }), 'PullRequest');
});

test('redactSensitiveText masks secrets, Bearer tokens, and Azure SAS parameters', () => {
  const raw = 'Error Bearer eyJhbGci.token.sig calling https://blob.core.windows.net/c/a.zip?sv=2023&sig=SECRET_SIG&se=2026 with my-client-secret';
  const safe = redactSensitiveText(raw, ['my-client-secret']);
  assert.ok(!safe.includes('my-client-secret'));
  assert.ok(!safe.includes('eyJhbGci.token.sig'));
  assert.ok(!safe.includes('SECRET_SIG'));
  assert.ok(safe.includes('Bearer [REDACTED]'));
  assert.ok(safe.includes('sig=[REDACTED]'));
});

test('mergeSubmissionPayload preserves Pricing v2, forces Manual publish, and merges images/trailers', () => {
  const cloned = {
    pricing: { trialPeriod: 'NoFreeTrial', priceId: 'Free', marketSpecificPricings: { US: 'Free' } },
    targetPublishMode: 'Immediate',
    applicationPackages: [{ fileName: 'old.msixupload', fileStatus: 'Uploaded', version: '1.0.0.0' }],
    listings: {
      'en-US': {
        baseListing: {
          title: 'Old Title',
          images: [
            { fileName: 'assets/store-logo-300x300.png', fileStatus: 'Uploaded', imageType: 'Icon', description: 'Old icon' },
            { fileName: 'screenshots/01-dashboard.png', fileStatus: 'Uploaded', imageType: 'Screenshot', description: 'Old cap' },
            { fileName: 'screenshots/09-old.png', fileStatus: 'Uploaded', imageType: 'Screenshot', description: 'Remove me' },
          ],
        },
      },
    },
    trailers: [
      {
        id: 'tr-1',
        videoFileName: 'trailers/01-ha-windows-overview.mp4',
        trailerAssets: {
          'en-US': {
            title: 'Old Trailer',
            imageList: [{ fileName: 'trailers/01-ha-windows-overview-thumbnail.png', fileStatus: 'Uploaded', description: 'Thumb' }],
          },
        },
      },
    ],
  };

  const delta = {
    applicationCategory: 'UtilitiesAndTools_HomeAutomation',
    notesForCertification: 'Updated cert notes',
    listings: {
      'en-us': {
        baseListing: {
          releaseNotes: 'Fixes in 1.1.0',
          images: [
            { fileName: 'assets/store-logo-300x300.png', fileStatus: 'PendingUpload', imageType: 'Icon', description: 'New icon' },
            { fileName: 'screenshots/01-dashboard.png', fileStatus: 'Uploaded', imageType: 'Screenshot', description: 'New cap' },
            { fileName: 'screenshots/09-old.png', fileStatus: 'PendingDelete', imageType: 'Screenshot' },
          ],
        },
      },
    },
    trailers: [
      {
        videoFileName: 'trailers/01-ha-windows-overview.mp4',
        videoFileStatus: 'Uploaded',
        trailerAssets: {
          'en-us': {
            title: 'Overview',
            imageList: [{ fileName: 'trailers/01-ha-windows-overview-thumbnail.png', fileStatus: 'Uploaded', description: 'Thumb' }],
            closedCaptions: [{ fileName: 'trailers/01-ha-windows-overview.en-US.vtt', fileStatus: 'PendingUpload' }],
          },
        },
      },
    ],
  };

  const { payload, requiredListingFiles } = mergeSubmissionPayload({
    clonedSubmission: cloned,
    msixuploadFileName: 'HAWindows_1.1.0.0_x64_arm64.msixupload',
    deltaSubmissionApi: delta,
  });

  // Pricing v2 untouched; publish mode forced Manual
  assert.deepEqual(payload.pricing, cloned.pricing);
  assert.equal(payload.targetPublishMode, 'Manual');
  assert.equal(payload.applicationCategory, 'UtilitiesAndTools_HomeAutomation');
  assert.equal(payload.applicationPackages[0].fileStatus, 'PendingDelete');
  assert.equal(payload.applicationPackages[1].fileName, 'HAWindows_1.1.0.0_x64_arm64.msixupload');
  assert.equal(payload.applicationPackages[1].fileStatus, 'PendingUpload');

  // Locale casing reconciled to existing 'en-US'
  const imgs = payload.listings['en-US'].baseListing.images;
  assert.equal(imgs.find(i => i.fileName === 'assets/store-logo-300x300.png' && i.fileStatus === 'PendingDelete')?.imageType, 'Icon');
  assert.equal(imgs.find(i => i.fileName === 'assets/store-logo-300x300.png' && i.fileStatus === 'PendingUpload')?.description, 'New icon');
  assert.equal(imgs.find(i => i.fileName === 'screenshots/01-dashboard.png')?.description, 'New cap');
  assert.equal(imgs.find(i => i.fileName === 'screenshots/09-old.png')?.fileStatus, 'PendingDelete');

  // Only PendingUpload icon + PendingUpload .vtt required (unchanged .mp4 and .png omitted)
  assert.deepEqual(requiredListingFiles, [
    'assets/store-logo-300x300.png',
    'trailers/01-ha-windows-overview.en-US.vtt',
  ]);
});

test('uploadZipToBlobSas supports single-PUT with retry and chunked block-list upload', async () => {
  const work = mkdtempSync(join(tmpdir(), 'ha-sas-test-'));
  try {
    const zipPath = join(work, 'payload.zip');
    writeFileSync(zipPath, Buffer.alloc(1024, 0x41));

    let calls = 0;
    const singleRes = await uploadZipToBlobSas({
      sasUrl: 'https://blob.example/container/sub.zip?sig=secret',
      zipPath,
      singlePutMaxBytes: 4096,
      sleepImpl: async () => {},
      fetchImpl: async () => {
        calls++;
        return calls === 1 ? makeJsonResponse('throttle', 429) : makeJsonResponse('', 201);
      },
    });
    assert.equal(singleRes.mode, 'single-put');
    assert.equal(calls, 2);

    const urls = [];
    const chunkRes = await uploadZipToBlobSas({
      sasUrl: 'https://blob.example/container/sub.zip?sig=secret',
      zipPath,
      singlePutMaxBytes: 512,
      blockSizeBytes: 400,
      sleepImpl: async () => {},
      fetchImpl: async (url) => {
        urls.push(url);
        return makeJsonResponse('', 201);
      },
    });
    assert.equal(chunkRes.mode, 'block-list');
    assert.equal(chunkRes.blocks, 3);
    assert.equal(urls.length, 4);
    assert.ok(urls[3].includes('comp=blocklist'));
  } finally {
    rmSync(work, { recursive: true, force: true });
  }
});

test('createTokenProvider caches tokens and redacts secrets on error', async () => {
  let tokenCalls = 0;
  let clock = 1000;
  const tp = createTokenProvider({
    tenantId: 'contoso.onmicrosoft.com',
    clientId: 'cid',
    clientSecret: 'super-secret-value',
    nowMs: () => clock,
    fetchImpl: async () => {
      tokenCalls++;
      return makeJsonResponse({ access_token: 'tok-123', expires_in: 3600 });
    },
  });
  assert.equal(await tp.getAccessToken(), 'tok-123');
  assert.equal(await tp.getAccessToken(), 'tok-123');
  assert.equal(tokenCalls, 1);

  const failingTp = createTokenProvider({
    tenantId: 'contoso.onmicrosoft.com',
    clientId: 'cid',
    clientSecret: 'super-secret-value',
    fetchImpl: async () => makeJsonResponse('bad super-secret-value', 401),
  });
  await assert.rejects(() => failingTp.getAccessToken(), err => !err.message.includes('super-secret-value'));
});

test('pollCommitStatus handles success and terminal failure details', async () => {
  const states = [
    { status: 'CommitStarted' },
    { status: 'PreProcessing', statusDetails: { warnings: [{ code: 'W1', details: 'Minor' }] } },
  ];
  let idx = 0;
  const ok = await pollCommitStatus({
    submissionId: 'sub-1',
    fetchStatus: async () => states[idx++],
    intervalMs: 1,
    sleepImpl: async () => {},
  });
  assert.equal(ok.status, 'PreProcessing');

  await assert.rejects(
    () => pollCommitStatus({
      submissionId: 'sub-2',
      fetchStatus: async () => ({ status: 'CommitFailed', statusDetails: { errors: [{ code: 'E1', details: 'Bad zip' }] } }),
      intervalMs: 1,
      sleepImpl: async () => {},
    }),
    /CommitFailed.*E1: Bad zip/,
  );
});

test('submitToMicrosoftStore supports --dry-run, version regression guard, idempotent rerun, draft replacement, and full submit', async () => {
  const work = mkdtempSync(join(tmpdir(), 'ha-submit-test-'));
  try {
    const listingPath = join(work, 'listing.json');
    const msixPath = join(work, 'HAWindows_1.1.0.0_x64_arm64.msixupload');
    const bundlePath = join(work, 'HAWindows_1.1.0.0_store-listing.zip');

    writeFileSync(listingPath, JSON.stringify({ product: { storeProductId: '9N36V4TCWQ7S' } }));
    writeFileSync(msixPath, Buffer.from('msix-bytes'));
    writeZipFile(bundlePath, [
      {
        name: 'submission-api.json',
        data: Buffer.from(JSON.stringify({
          listings: {
            'en-us': {
              baseListing: {
                releaseNotes: 'v1.1.0 notes',
                images: [{ fileName: 'assets/store-logo-300x300.png', fileStatus: 'PendingUpload', imageType: 'Icon', description: 'Icon' }],
              },
            },
          },
        })),
      },
      { name: 'assets/store-logo-300x300.png', data: Buffer.from('png-bytes') },
    ]);

    assert.equal(readStoreProductId(listingPath, '9N36V4TCWQ7S'), '9N36V4TCWQ7S');
    assert.throws(() => readStoreProductId(listingPath, '9WRONGID1234'), /does not match/);
    assert.equal(compareVersions('1.1.0.0', '1.0.0.0') > 0, true);

    // 1. Dry-run
    const dry = await submitToMicrosoftStore({
      listingJsonPath: listingPath,
      msixuploadPath: msixPath,
      storeListingZipPath: bundlePath,
      packageVersion: '1.1.0.0',
      dryRun: true,
    });
    assert.equal(dry.mode, 'dry-run');
    assert.deepEqual(dry.uploadFiles, ['HAWindows_1.1.0.0_x64_arm64.msixupload', 'assets/store-logo-300x300.png']);

    // 2. Version regression rejected
    await assert.rejects(() => submitToMicrosoftStore({
      listingJsonPath: listingPath,
      msixuploadPath: msixPath,
      storeListingZipPath: bundlePath,
      packageVersion: '1.0.0.0',
      tenantId: 't', clientId: 'c', clientSecret: 's',
      sleepImpl: async () => {},
      fetchImpl: async (url) => {
        if (url.includes('/oauth2/token')) return makeJsonResponse({ access_token: 'tok', expires_in: 3600 });
        if (url.endsWith('/applications/9N36V4TCWQ7S')) return makeJsonResponse({ lastPublishedApplicationSubmission: { id: 'pub-1' } });
        if (url.endsWith('/submissions/pub-1')) return makeJsonResponse({ applicationPackages: [{ version: '1.0.0.0', fileStatus: 'Uploaded' }] });
        throw new Error(`Unexpected URL ${url}`);
      },
    }), /not newer than already-published/);

    // 3. Idempotent rerun on already-committed pending submission
    const already = await submitToMicrosoftStore({
      listingJsonPath: listingPath,
      msixuploadPath: msixPath,
      storeListingZipPath: bundlePath,
      packageVersion: '1.1.0.0',
      tenantId: 't', clientId: 'c', clientSecret: 's',
      sleepImpl: async () => {},
      log: () => {},
      fetchImpl: async (url) => {
        if (url.includes('/oauth2/token')) return makeJsonResponse({ access_token: 'tok', expires_in: 3600 });
        if (url.endsWith('/applications/9N36V4TCWQ7S')) return makeJsonResponse({ pendingApplicationSubmission: { id: 'pend-1' } });
        if (url.endsWith('/submissions/pend-1')) return makeJsonResponse({ status: 'Certification', applicationPackages: [{ version: '1.1.0.0', fileStatus: 'Uploaded' }] });
        if (url.endsWith('/submissions/pend-1/status')) return makeJsonResponse({ status: 'Certification' });
        throw new Error(`Unexpected URL ${url}`);
      },
    });
    assert.equal(already.mode, 'already-submitted');
    assert.equal(already.submissionId, 'pend-1');

    // 4. Uncommitted draft blocked without replacePendingStoreDraft, replaced when true
    let deletedDraft = false;
    const fullRunFetch = async (url, opts) => {
      const m = opts?.method ?? 'GET';
      if (url.includes('/oauth2/token')) return makeJsonResponse({ access_token: 'tok', expires_in: 3600 });
      if (m === 'GET' && url.endsWith('/applications/9N36V4TCWQ7S')) return makeJsonResponse({ pendingApplicationSubmission: { id: 'draft-1' } });
      if (m === 'GET' && url.endsWith('/submissions/draft-1')) return makeJsonResponse({ status: 'PendingCommit', applicationPackages: [] });
      if (m === 'GET' && url.endsWith('/submissions/draft-1/status')) return makeJsonResponse({ status: 'PendingCommit' });
      if (m === 'DELETE' && url.endsWith('/submissions/draft-1')) { deletedDraft = true; return makeJsonResponse('', 204); }
      if (m === 'POST' && url.endsWith('/submissions')) return makeJsonResponse({ id: 'sub-new', fileUploadUrl: 'https://blob.example/upload?sig=abc', pricing: { priceId: 'Free' }, applicationPackages: [], listings: {} });
      if (m === 'PUT' && url.startsWith('https://blob.example/upload')) return makeJsonResponse('', 201);
      if (m === 'PUT' && url.endsWith('/submissions/sub-new')) return makeJsonResponse({ id: 'sub-new' });
      if (m === 'POST' && url.endsWith('/submissions/sub-new/commit')) return makeJsonResponse('', 202);
      if (m === 'GET' && url.endsWith('/submissions/sub-new/status')) return makeJsonResponse({ status: 'PreProcessing' });
      throw new Error(`Unexpected ${m} ${url}`);
    };

    await assert.rejects(() => submitToMicrosoftStore({
      listingJsonPath: listingPath,
      msixuploadPath: msixPath,
      storeListingZipPath: bundlePath,
      packageVersion: '1.1.0.0',
      tenantId: 't', clientId: 'c', clientSecret: 's',
      replacePendingStoreDraft: false,
      sleepImpl: async () => {},
      log: () => {},
      fetchImpl: fullRunFetch,
    }), /replace_pending_store_draft=true/);

    const submitted = await submitToMicrosoftStore({
      listingJsonPath: listingPath,
      msixuploadPath: msixPath,
      storeListingZipPath: bundlePath,
      packageVersion: '1.1.0.0',
      tenantId: 't', clientId: 'c', clientSecret: 's',
      replacePendingStoreDraft: true,
      sleepImpl: async () => {},
      log: () => {},
      fetchImpl: fullRunFetch,
    });
    assert.equal(deletedDraft, true);
    assert.equal(submitted.mode, 'submitted');
    assert.equal(submitted.submissionId, 'sub-new');
    assert.equal(submitted.status, 'PreProcessing');
  } finally {
    rmSync(work, { recursive: true, force: true });
  }
});
