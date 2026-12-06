// The handlers of the messages about a client's own job: request and adopt (register it), started, done, and report
// (the end of a job whose command ended while no scheduler listened).

import { ProtocolVersion } from "./constants.ts";
import {
  environmentField,
  idField,
  markField,
  numberField,
  quarantineField,
  remoteField,
  send,
  shareField,
  shareReasonField,
  type Incoming,
} from "./protocol.ts";
import type { Connection, MessageHandler } from "./server-connection.ts";
import type { ServerJob } from "./server-job.ts";
import {
  outcomeOfEnd,
  planRegistration,
  planReport,
  type ClientIdentity,
  type CommandEnd,
} from "./server-job-state.ts";
import { formatJobId } from "./job-id.ts";

/** How the command ended, as "done" and "report" say it. */
function endOf(message: Incoming): CommandEnd {
  return {
    completed: message.completed === true,
    // Protocol 2 clients send no exit code: their outcome is unknown ('lost')
    exitCode: typeof message.exitCode === "number" ? message.exitCode : null,
    cancelled: message.cancelled === true,
  };
}

/** What a request or adopt says about the client that sends it. */
function identityOf(message: Incoming): ClientIdentity {
  return {
    pid: numberField(message, "pid"),
    queuedAt: numberField(message, "queuedAt"),
    commandPid: numberField(message, "commandPid"),
    spawnedAt: numberField(message, "spawnedAt"),
  };
}

/**
 * Plans a request or adopt against the record under the id the client brings, and applies what the plan does not
 * leave to the caller: a refusal, a re-bind, or the end of an old record. Returns the id to create a record under, or
 * null when the message is answered.
 */
function register(connection: Connection, message: Incoming, type: "request" | "adopt"): number | null {
  const server = connection.server;
  const wanted = idField(message, "id");
  const record = wanted === null ? undefined : server.find(wanted);
  const final = wanted === null ? undefined : server.outcomes.get(wanted);
  const plan = planRegistration(type, record, final, identityOf(message));
  switch (plan.kind) {
    case "refuse-cancelled":
      server.log(`${type} ${formatJobId(wanted ?? 0)}: cancelled while its client was away`);
      connection.reply({ type: "cancelled", id: wanted ?? 0, reason: "cancelled while its client was away" });
      return null;
    case "rebind":
      if (record !== undefined) {
        rebind(connection, record, message, plan);
      }
      return null;
    case "create-as-new-id":
      if (plan.finalize && record !== undefined) {
        server.finish(record, "lost", `its client queued again as a new job`);
      }
      return server.nextId++;
    case "create":
      if (record !== undefined && record.stub) {
        // The job of an earlier scheduler is back: its record replaces the id-only one
        server.scheduler.detach(record);
        server.records.delete(record.id);
      }
      return server.chooseId(wanted);
  }
}

/** The client's own record gets the new connection; its weight, place and dependency stay the server's. */
function rebind(
  connection: Connection,
  job: ServerJob,
  message: Incoming,
  plan: { to: "waiting" | "running"; resendGrant: boolean; resendCancel: boolean },
): void {
  const { server, socket } = connection;
  const scheduler = server.scheduler;
  server.bind(job, connection);
  if (job.gpuTurn === true && job.share === "shared" && shareField(message) === undefined) {
    // The turn registers again without a share (it gave the share up, and its downgrade did not reach us before the
    // connection dropped): what it asks for now counts. The use of the resource is counted from the running turns on
    // every grant, so a running turn stops counting as shared at once.
    job.share = "exclusive";
    job.shareReason = shareReasonField(message, "exclusive") ?? "rebind";
    server.log(`re-bind ${formatJobId(job.id)}: counted as an exclusive turn, as it asks`);
  }
  const incomingRemote = message.type === "adopt" ? remoteField(message) : job.remote;
  const previousRemote = job.remote;
  const cmdPid = numberField(message, "commandPid");
  if (cmdPid > 0 && (job.commandPid === 0 || (message.type === "adopt" && previousRemote !== incomingRemote))) {
    job.commandPid = cmdPid;
    job.spawnedAt = numberField(message, "spawnedAt");
  }
  job.mark = markField(message) ?? job.mark; // the mark an adopt reports is what the command carries
  if (plan.to === "running" && job.phase !== "running") {
    // Its command runs: the grant was not saved before a crash, or a provisional end is taken back
    scheduler.detach(job);
    if (message.type === "adopt") {
      job.remote = incomingRemote;
    }
    job.provisional = null;
    job.grantedAt = job.spawnedAt;
    job.phase = "running";
    scheduler.adopt(job);
  } else if (message.type === "adopt" && job.phase === "running" && previousRemote !== incomingRemote) {
    scheduler.detach(job);
    job.remote = incomingRemote;
    if (incomingRemote === undefined && previousRemote !== undefined && job.offload === "auto") {
      job.offload = "never";
    }
    if (job.spawnedAt > 0) {
      job.grantedAt = job.spawnedAt;
    }
    scheduler.adopt(job);
    server.log(`re-bind ${formatJobId(job.id)}: remote ${previousRemote ?? "local"} -> ${incomingRemote ?? "local"}`);
  }
  server.log(`re-bind ${formatJobId(job.id)} (${job.phase}) pid ${job.pid}: ${job.command}`);
  if (job.phase === "waiting") {
    job.lastPosition = -1;
    send(socket, server.queuedMessage(job));
  } else if (plan.resendGrant) {
    send(socket, server.grantMessage(job));
  } else {
    send(socket, { type: "adopted", id: job.id, protocol: ProtocolVersion });
  }
  if (plan.resendCancel) {
    send(socket, { type: "cancelled", id: job.id, reason: "cancel requested" });
  }
  server.idleSince = Date.now();
}

/** request: a new job, or a waiting job that queues again (after a restart, or a dropped connection) under its id. */
function request(connection: Connection, message: Incoming): void {
  const { server, socket } = connection;
  const scheduler = server.scheduler;
  if (connection.job !== null) {
    return;
  }
  const id = register(connection, message, "request");
  if (id === null) {
    return;
  }
  const created = server.createJob({ ...message, grantedAt: 0 }, id, "waiting");
  const after = created.after;
  // A predecessor was queued before this job, so its id is lower: a later or the same id would wait for ever
  // (on itself, or in a cycle of two), also during the startup grace, when the predecessor is not checked yet
  if (after !== null && after >= created.id) {
    connection.reply({
      type: "error",
      code: "unknown-job",
      message: `--after: ${formatJobId(after)} was not queued before ${formatJobId(created.id)}`,
    });
    return;
  }
  const unknown = after !== null && server.find(after) === undefined;
  // An id it never knew is a usage error; a predecessor that already ended is handled like any other: the job is
  // queued, and settle grants or cancels it on the recorded outcome
  if (after !== null && unknown && Date.now() >= scheduler.holdUntil && !server.outcomes.has(after)) {
    connection.reply({
      type: "error",
      code: "unknown-job",
      message: `--after: no job ${after} (never queued, or ended too long ago)`,
    });
    return;
  }
  const remoteError = scheduler.remoteRefusalReason(created);
  if (remoteError !== null) {
    connection.reply({ type: "error", code: "remote-ineligible", message: remoteError });
    return;
  }
  const job = created;
  server.records.set(job.id, job);
  server.bind(job, connection);
  const environment = environmentField(message);
  server.log(
    `queue ${formatJobId(job.id)} weight ${job.weight}${job.gpu ? " gpu" : ""}` +
      `${after !== null ? ` after ${formatJobId(after)}` : ""} pid ${job.pid} cwd ${job.cwd} worktree ${job.worktree}` +
      `${environment !== undefined ? ` env ${environment.hash}` : ""}: ${job.command}`,
  );
  const differs = environment !== undefined ? server.environmentChange(job, environment.keys) : null;
  if (differs !== null) {
    server.log(differs);
  }
  scheduler.add(job);
  // The id first, so that the caller can ask about its job (status <id>) whatever happens next; settle grants
  send(socket, server.queuedMessage(job));
}

/** adopt: a running job re-registers after its connection dropped or the scheduler restarted. */
function adopt(connection: Connection, message: Incoming): void {
  const { server, socket } = connection;
  if (connection.job !== null) {
    return;
  }
  // Its own record (held while the client was away) is re-bound under its id; a record of another client with the
  // same pid is never touched
  const id = register(connection, message, "adopt");
  if (id === null) {
    return;
  }
  // A re-registering job started its command before this scheduler: its run time counts from that start
  const job = server.createJob({ ...message, grantedAt: numberField(message, "spawnedAt") }, id, "running");
  server.records.set(job.id, job);
  server.bind(job, connection);
  server.scheduler.adopt(job);
  server.log(
    `adopt ${formatJobId(job.id)} weight ${job.weight} pid ${job.pid} command ${job.commandPid}: ${job.command}`,
  );
  send(socket, { type: "adopted", id: job.id, protocol: ProtocolVersion });
  server.idleSince = Date.now();
}

/** started: the client started the command (its process, for the slot of a lost client). */
function started(connection: Connection, message: Incoming): void {
  const job = connection.job;
  if (job !== null) {
    job.commandPid = numberField(message, "commandPid");
    job.spawnedAt = numberField(message, "spawnedAt") || Date.now();
    job.mark = markField(message); // exactly what the command carries; a stop never computes one
  }
}

/**
 * downgrade: a granted shared GPU turn becomes an exclusive one that waits again under its id (the client found that
 * what it judged the share on no longer holds). It leaves the running turns, so that the resource is free of it at
 * once, and queues like the turn it was (same id and queue time), asking for the resource alone. Answered with the
 * queued message; any other job (not a turn, not granted, not shared) gets an error and stays as it is.
 */
function downgrade(connection: Connection, message: Incoming): void {
  const { server, socket } = connection;
  const job = connection.job;
  if (job === null || job.phase !== "running" || job.gpuTurn !== true || job.share !== "shared") {
    // Not a reply that ends the connection: the job goes on as it was
    send(socket, { type: "error", code: "not-downgradable", message: "downgrade: not a granted shared GPU turn" });
    return;
  }
  server.scheduler.detach(job);
  job.share = "exclusive";
  job.shareReason = shareReasonField(message, "exclusive") ?? "downgrade";
  job.phase = "waiting";
  job.epoch++;
  job.grantedAt = 0;
  job.lastPosition = -1;
  server.scheduler.add(job);
  server.log(`downgrade ${formatJobId(job.id)}: waits again as an exclusive turn`);
  send(socket, server.queuedMessage(job));
}

/**
 * fallback-local: a remotely granted job whose transport failed before execution releases its remote slot and
 * waits again under the same id for a local CPU slot (`offload` becomes "never").
 */
function fallbackLocal(connection: Connection, message: Incoming): void {
  const { server, socket } = connection;
  const job = connection.job;
  const requestedId = idField(message, "id");
  if (job === null || (requestedId !== null && requestedId !== job.id)) {
    send(socket, {
      type: "error",
      code: "not-remote",
      message: "fallback-local: no matching remote job on this connection",
    });
    return;
  }
  if (job.offload === "force") {
    send(socket, {
      type: "error",
      code: "remote-ineligible",
      message: "fallback-local: --remote job cannot fall back to local execution",
    });
    return;
  }
  if (job.phase === "waiting" && job.remote === undefined && (job.offload === undefined || job.offload === "never")) {
    job.offload = "never";
    send(socket, server.queuedMessage(job));
    return;
  }
  if (job.phase !== "running" || job.remote === undefined) {
    send(socket, {
      type: "error",
      code: "not-remote",
      message: "fallback-local: job is not running on a remote worker",
    });
    return;
  }
  if (job.cancelPending) {
    server.finish(job, "cancelled", "cancelled");
    return;
  }
  const prevRemote = job.remote;
  server.scheduler.detach(job);
  job.remote = undefined;
  job.offload = "never";
  job.phase = "waiting";
  job.epoch++;
  job.grantedAt = 0;
  job.commandPid = 0;
  job.spawnedAt = 0;
  job.lastPosition = -1;
  job.lastStartAt = null;
  job.lastWaitFor = undefined;
  job.backfilled = undefined;
  job.startNow = undefined;
  job.adopted = undefined;
  server.scheduler.add(job);
  server.log(`fallback-local ${formatJobId(job.id)}: detached from remote ${prevRemote}; waiting for local slot`);
  send(socket, server.queuedMessage(job));
}

/** done: the command ended; the slot is freed, the outcome recorded, and the receipt given. */
function done(connection: Connection, message: Incoming): void {
  const { server, socket } = connection;
  const job = connection.job;
  if (job === null) {
    return;
  }
  job.done = true;
  job.completed = message.completed === true;
  // Protocol 2 clients send no exit code: their outcome is unknown ('lost')
  job.exitCode = typeof message.exitCode === "number" ? message.exitCode : null;
  const quarantine = quarantineField(message);
  if (quarantine !== undefined) {
    job.quarantine = quarantine;
  }
  if (!server.stopping && job.phase === "running") {
    // The command has ended: free the slot and record the outcome now (settle saves it at the end of this message),
    // then give the receipt. A stopping scheduler saves nothing and gives none: the client then reports the outcome to
    // the next one.
    const ended = job;
    // Cancelled: the client says so (also to a scheduler that restarted meanwhile and has no cancelPending), or this
    // scheduler cancelled it and the command did not succeed first (a success that crosses the cancel wins)
    const outcome = outcomeOfEnd(endOf(message), ended.cancelPending);
    server.finish(ended, outcome, "done");
    send(socket, { type: "done-ok", id: ended.id });
  }
}

/**
 * report: the end of a job whose command ended while its client had no connection (the scheduler restarted, or only the
 * connection dropped), for the jobs that wait for it (planReport). It ends a held record, and replaces a provisional
 * "lost"; a final outcome stays as it is.
 */
function report(connection: Connection, message: Incoming): void {
  const server = connection.server;
  const id = idField(message, "id");
  const record = id === null ? undefined : server.find(id);
  const reporter = { pid: numberField(message, "pid"), queuedAt: numberField(message, "queuedAt") };
  const step = id === null ? "ignore" : planReport(record, server.outcomes.get(id), reporter, endOf(message));
  const quarantine = quarantineField(message);
  if (step === "ignore") {
    server.log(id === null ? "report ignored" : `report ${formatJobId(id)} ignored`);
  } else if (record === undefined) {
    if (id !== null) {
      server.log(`report ${formatJobId(id)}: ${step.end}`);
      if (quarantine !== undefined) {
        server.recordQuarantine(id, quarantine);
      }
      server.recordOutcome(id, step.end);
    }
  } else {
    // Its old connection may not have closed here yet (the client saw the close first): it ends with the record
    if (quarantine !== undefined) {
      record.quarantine = quarantine;
    }
    const old = record.connection;
    server.finish(record, step.end, "its client reported");
    old?.socket.destroy();
  }
  connection.reply({ type: "reported", id: id ?? 0 });
}

export const JobMessages: Readonly<Record<string, MessageHandler>> = {
  request,
  adopt,
  started,
  done,
  report,
  downgrade,
  "fallback-local": fallbackLocal,
};
