# Evidence Review

Would video creators pay extra for better clip selection? One creator already pays $58 per month for a tool and publishes two of its thirty suggested clips. Evidence Review lets a researcher inspect the source, classify what the speaker actually did, and decide how that bears on the hypothesis.

[Try the browser demo](https://kfros.github.io/evidence-review/) · [Download the offline demo](https://kfros.github.io/evidence-review/evidence-review-demo.zip)

## Run the .NET application

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). Run the following in a terminal:

```sh
git clone https://github.com/kfros/evidence-review.git
cd evidence-review
dotnet run --project src/EvidenceReview.csproj
```

Open **http://127.0.0.1:5088**. The app reads the bundled public case and runs the C# extraction rules locally. No account, API key, database server or model download is required. Stop the process with Ctrl+C.

1. Open **One creator, three posts**. Compare the three links and expand the excerpt. All three are kept in one source group.
2. On the existing-spend observation, choose **Context**, explain what the payment purchased, and click **Accept**. The original proposal stays visible.
3. Restart the app to resume the same review. **Export review JSON** downloads the groups, source snapshots, original proposals, current labels, notes and decisions.

The browser demo is a static snapshot with browser-local decisions. The ASP.NET Core app runs the extraction and stores decisions on disk. Set `EVIDENCE_DATA_DIR` before launch to choose a review directory (default: `EvidenceReview.Public/reviews` under the operating system's local application data folder). Set `EVIDENCE_PORT` to use another loopback port.

## How the evidence is reviewed

| Stage | What the implementation does |
| --- | --- |
| [Public case](src/clips.json) and [grouping](src/Review.cs) | Five public links form three groups. Matching long excerpts share a group only if their speaker and origin also match. Short texts and unknown speakers stay separate. |
| [Rule extraction](src/LocalExtractor.cs) | Proposes observations such as existing spend, a switch or willingness to pay. A rule match starts as a candidate for review. |
| [Model extraction](src/ModelExtractor.cs) | Requests structured JSON from an optional chat-completions provider. Each quote must occur verbatim in its source. A valid quote can still have an incorrect interpretation. |
| [Review and persistence](src/ReviewStore.cs) | Keeps proposed and reviewed labels separately, flags a possible confusion between payment and intent, and limits sources of uncertain origin to context. Extraction is saved after every group succeeds. Revision checks protect decisions in concurrent tabs. |

**An example of a model error.** During development a model treated an existing subscription as willingness to pay for a separate service. Exact-quote validation alone cannot catch that mistake. The app flags the disagreement with the rules and lets the reviewer decide. A regression test reproduces this case with a controlled model response.

## Run the tests

From the repository root:

```sh
dotnet test EvidenceReview.slnx
```

The [xUnit tests](tests) cover duplicate sources and different speakers, current spending vs. future intent, literal quote matching, persisted edits, concurrent opens, stale writes and retrying an incomplete model run. The model tests use a local HTTP handler so they run without credentials or network calls to an AI service. The first NuGet restore requires internet access.

## Optional model review

Configure a compatible chat-completions endpoint that supports `response_format: {"type":"json_object"}`. Set these environment variables in the terminal that launches the app:

| Variable | Value |
| --- | --- |
| `EVIDENCE_LLM_URL` | Full endpoint URL, including `/chat/completions`. Use HTTPS for a remote provider or HTTP on loopback. |
| `EVIDENCE_LLM_MODEL` | A model ID available from that endpoint. |
| `EVIDENCE_LLM_KEY` | Bearer key if the endpoint requires one. |

Restart the app and click **Review with** followed by the model name. On the first run, the app sends the hypothesis, origin and excerpt once per source group. A rules review and a model review each retain their own decisions. Returning to the same case, model ID and prompt version reopens its saved review.
