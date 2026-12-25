# Retrieval Benchmark Results

- **Date (UTC):** 2026-12-25
- **Embedding Model:** `nomic-embed-text` (`768` dims, digest `0a109f422b47...`)
- **Corpus:** 60 fictional incidents | **Queries:** 30 paraphrased queries (0 shared 6-word shingles)
- **Selected default mode:** **`vector`** (highest Recall@5, tiebreak MRR, tiebreak simplicity)

| Mode | Hits@5 | Recall@5 | MRR |
| --- | --- | --- | --- |
| `text` (BM25) | 30/30 | 100,0% | 0,883 |
| `vector` (cosine) | 30/30 | 100,0% | 0,961 |
| `hybrid` (RRF k=60) | 30/30 | 100,0% | 0,961 |