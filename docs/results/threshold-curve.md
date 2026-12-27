# Curva de Corte de Similaridade Cosseno (`dev`, n=40)

- **Modelo de embeddings:** `nomic-embed-text` (prefixo `search_query:` vs `data/embeddings/incidents.json`)
- **Calibrado exclusivamente em `data/eval/dev.json`** (`25` com causa + `15` `unknown`). `final.json` **não** foi consultado.

| Corte (`minCosineSimilarity`) | Com causa: top-5 mantido | Casos certos perdidos | Com causa: top-1 acima do corte | `unknown`: slots irrelevantes removidos | `unknown`: casos com 0 incidentes |
| --- | --- | --- | --- | --- | --- |
| 0,40 | 25/25 | 0 | 25/25 | 0/75 (0,0%) | 0/15 |
| 0,45 | 25/25 | 0 | 25/25 | 0/75 (0,0%) | 0/15 |
| 0,50 | 25/25 | 0 | 25/25 | 0/75 (0,0%) | 0/15 |
| 0,55 | 25/25 | 0 | 25/25 | 1/75 (1,3%) | 0/15 |
| 0,60 | 25/25 | 0 | 25/25 | 13/75 (17,3%) | 1/15 |
| 0,65 | 25/25 | 0 | 25/25 | 53/75 (70,7%) | 8/15 |
| 0,70 | 25/25 | 0 | 25/25 | 74/75 (98,7%) | 14/15 |
| 0,75 | 20/25 | 5 | 20/25 | 75/75 (100,0%) | 15/15 |
| 0,80 | 3/25 | 22 | 3/25 | 75/75 (100,0%) | 15/15 |