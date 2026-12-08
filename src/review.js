"use strict";

const byId = id => document.getElementById(id);
const labels = {
  spend: "Existing spend", switch: "Switched products", intent: "Willingness to pay",
  workaround: "Workaround", friction: "Friction", benefit: "Incumbent benefit", other: "Other",
  supports: "Supports", challenges: "Challenges", context: "Context", unclear: "Undetermined",
  pending: "To review", accepted: "Accepted", rejected: "Rejected"
};
let config, review, groupId;
let busy = false;

function element(tag, text, className) {
  const node = document.createElement(tag);
  if (text !== undefined) node.textContent = text;
  if (className) node.className = className;
  return node;
}

async function request(path, method = "GET", data) {
  const headers = {"X-Evidence-Client": "local"};
  if (data) headers["Content-Type"] = "application/json";
  const res = await fetch(path, {method, headers, body: data && JSON.stringify(data)});
  if (!res.ok) {
    const body = await res.json().catch(() => ({}));
    throw new Error(body.error || "Request failed (HTTP " + res.status + ").");
  }
  return res.json();
}

async function action(task) {
  if (busy) return;
  busy = true;
  byId("desk").inert = true;
  byId("mode").disabled = true;
  byId("message").textContent = "Working…";
  try {
    await task();
    render();
    byId("message").textContent = "";
  } catch (error) {
    byId("message").textContent = error.message;
  } finally {
    busy = false;
    byId("desk").inert = false;
    byId("mode").disabled = false;
  }
}

function choice(caption, values, current) {
  const label = element("label", caption);
  const input = element("select");
  for (const key of values) input.add(new Option(labels[key], key, false, key === current));
  label.append(input);
  return {label, input};
}

function renderCard(card, source) {
  const article = element("article", undefined, "observation");
  const head = element("div", undefined, "head");
  head.append(element("h3", "Observation " + card.id), element("span", labels[card.status], "status"));
  article.append(head, element("blockquote", card.current.quote));
  if (card.hint) article.append(element("p", card.hint, "scope"));
  article.append(element("p", "Proposed: " + labels[card.proposed.signal] + " · " +
    labels[card.proposed.relation] + ". " + card.proposed.reading, "scope"));
  const signal = choice("What happened?", config.signals, card.current.signal);
  const relations = source.origin === "ORGANIC_DISCUSSION" ? config.relations : ["context"];
  const relation = choice("Bearing on the hypothesis", relations, card.current.relation);
  const fields = element("div", undefined, "choices");
  fields.append(signal.label, relation.label);
  const noteLabel = element("label", "Review note");
  const note = element("textarea");
  note.value = card.note;
  note.maxLength = 1000;
  noteLabel.append(note);
  const buttons = element("div", undefined, "actions");
  for (const [status, caption] of [["accepted","Accept"], ["rejected","Reject"], ["pending","Reopen"]]) {
    if (status === "pending" && card.status === "pending") continue;
    const button = element("button", caption, status === "accepted" ? "primary" : "");
    button.onclick = () => action(async () => {
      review = await request("/api/reviews/" + review.mode + "/cards/" + card.id, "PUT", {
        revision: review.revision, signal: signal.input.value, relation: relation.input.value,
        status, note: note.value
      });
    });
    buttons.append(button);
  }
  article.append(fields, noteLabel, buttons);
  return article;
}

function render() {
  const group = review.groups.find(g => g.id === groupId) || review.groups[0];
  const source = group.sources[0];
  groupId = group.id;
  byId("desk").hidden = false;
  byId("hypothesis").textContent = review.hypothesis;
  const reviewed = review.cards.filter(c => c.status !== "pending").length;
  const total = review.groups.reduce((n, g) => n + g.sources.length, 0);
  byId("counts").textContent = [total + " source links", review.groups.length + " groups",
    reviewed + " / " + review.cards.length + " observations reviewed", review.modelName || "Local rules"].join(" · ");
  byId("sources").replaceChildren(...review.groups.map(g => {
    const button = element("button", g.sources[0].title, "source");
    button.setAttribute("aria-pressed", String(g.id === group.id));
    button.onclick = () => { groupId = g.id; render(); };
    return button;
  }));
  const links = element("div", undefined, "links");
  for (const item of group.sources) {
    const link = element("a", new URL(item.url).host + " · " + item.id);
    link.href = item.url;
    link.target = "_blank";
    link.rel = "noopener noreferrer";
    links.append(link);
  }
  const excerpt = element("details");
  excerpt.append(element("summary", "Read the source excerpt"), element("p", source.text));
  const cards = review.cards.filter(c => c.groupId === group.id);
  const panel = byId("panel");
  panel.replaceChildren(element("h2", source.title), links, excerpt, ...cards.map(c => renderCard(c, source)));
  if (!cards.length) panel.append(element("p", "No observations proposed for this source."));
  const download = byId("download");
  download.href = "/api/reviews/" + review.mode + "/export";
  download.hidden = false;
  const modeButton = byId("mode");
  modeButton.hidden = !config.model;
  modeButton.textContent = review.mode === "rules" ? "Review with " + config.model : "Return to local rules";
  modeButton.onclick = () => action(async () => {
    const mode = review.mode === "rules" ? "llm" : "rules";
    review = await request("/api/reviews/" + mode, "POST");
  });
}

action(async () => {
  config = await request("/api/config");
  review = await request("/api/reviews/rules", "POST");
});
