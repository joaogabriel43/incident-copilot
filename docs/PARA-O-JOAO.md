# Para o João — Guia de Estudo e Defesa

Este arquivo é atualizado a cada sprint. **As respostas das perguntas não ficam aqui** — veja [docs/RESPOSTAS.md](RESPOSTAS.md).

## 1. As 3 Decisões Mais Importantes por Sprint

### Sprint 0 — Fundação
1. **Catálogo fechado de 8 diagnósticos SQL em vez de Text-to-SQL**
   - *Alternativa rejeitada:* deixar o LLM gerar `SELECT` validado por parser.
   - *Por quê:* mesmo um `SELECT` válido pode causar DoS (scan/cross join/spill) ou vazar tabelas não autorizadas; viola a decisão fechada 4.
2. **Dois bancos separados (`ShopDb` e `CopilotDb`) com logins distintos**
   - *Alternativa rejeitada:* um único banco com schemas `shop.*` e `copilot.*`.
   - *Por quê:* isola dados investigados de análises/auditoria e impede que `diag_reader` altere logs ou que um reset de cenário apague histórico.
3. **`Microsoft.Extensions.AI` com pipeline linear e 3 provedores (`Fake`, `Ollama`, `OpenAI` desligado)**
   - *Alternativa rejeitada:* Semantic Kernel ou Microsoft Agent Framework / loop de tool calling.
   - *Por quê:* o fluxo é linear e previsível; `OllamaSharp` implementa `IChatClient` nativamente e elimina acoplamento.

### Sprint 1 — Loja e Problemas Plantados
1. **Relógio simulado (`ops.SimulationClock`) para dados e diagnósticos de negócio**
   - *Alternativa rejeitada:* usar `SYSUTCDATETIME()` em todo o seed e cenários.
   - *Por quê:* com relógio real, cenários e testes ficariam desatualizados ou não determinísticos com o tempo.
2. **Cenários idempotentes com faixas de IDs reservadas e backup reversível (`ops.VolumeShiftBackup`)**
   - *Alternativa rejeitada:* recriar e re-popular `ShopDb` inteiro a cada teste.
   - *Por quê:* alternar cenários em milissegundos permite testes rápidos e confiáveis contra SQL Server real.
3. **Um único contêiner SQL Server 2025 compartilhado por coleção serial no Testcontainers**
   - *Alternativa rejeitada:* subir um contêiner novo por teste ou mockar o banco.
   - *Por quê:* DMVs, Query Store e bloqueios só existem de verdade no SQL Server, e um contêiner compartilhado mantém o tempo em ~31s dentro dos 8 GB de RAM do Docker.

### Sprint 2 — Diagnósticos
1. **Pedir `@maxRows + 1` (201) no SQL e cortar em 200 no reader**
   - *Alternativa rejeitada:* pedir `TOP (200)` e assumir que exatamente 200 linhas sempre significa truncamento.
   - *Por quê:* permite distinguir com exatidão entre "havia exatamente 200 linhas" e "havia mais dados e foi truncado".
2. **Permissões `GRANT SELECT` explícitas por tabela (sem `db_datareader`) + `DENY` explícito**
   - *Alternativa rejeitada:* dar `db_datareader` em todo o `ShopDb`.
   - *Por quê:* o teste prova que `diag_reader` não lê sequer tabelas não usadas (`dbo.AuditEvents`).
3. **Usar `CHARINDEX` em vez de `LIKE` para colunas entre colchetes nas DMVs e filtrar ruído `< 500`**
   - *Alternativa rejeitada:* usar `LIKE '[' + c.name + ']%'` e alarmar em qualquer linha da DMV.
   - *Por quê:* no T-SQL `[...]` é classe de caracteres wildcard, e um único seek isolado gera alarme falso.

### Sprint 3 — Incidentes Parecidos
1. **Usar `VECTOR(768)` nativo do SQL Server 2025 (busca exata `VECTOR_DISTANCE`)**
   - *Alternativa rejeitada:* índice DiskANN (preview) ou banco vetorial externo (Qdrant/pgvector).
   - *Por quê:* `VECTOR` + `VECTOR_DISTANCE` são GA no SQL Server 2025, funcionam nativamente com `SqlVector<float>` no EF Core 10 e evitam infra extra.
2. **Escolher `vector` como modo padrão guiado pelo benchmark medido (`ADR-0004`)**
   - *Alternativa rejeitada:* manter `hybrid` por "parecer mais sofisticado".
   - *Por quê:* em 30 consultas parafraseadas, `vector` e `hybrid` empataram em Recall@5 (`30/30`) e MRR (`0.961`); pela regra de desempate, o mais simples vence.
3. **Pré-computar embeddings (`nomic-embed-text`) com hash SHA-256 por item**
   - *Alternativa rejeitada:* chamar Ollama dentro de cada teste automatizado ou CI.
   - *Por quê:* mantém CI e testes rápidos, determinísticos e 100% offline, e o teste detecta se algum texto mudar sem regerar o vetor.

### Sprint 4 — Análise com IA
1. **Isolar dados não confiáveis em `<untrusted_data>` JSON e validar invariantes em código**
   - *Alternativa rejeitada:* confiar apenas em instruções de texto ("por favor ignore injeções") no prompt.
   - *Por quê:* LLMs não oferecem garantia forte de segurança; whitelist, validação de parâmetros e `CitationValidator` impõem as regras de forma determinística.
2. **Fallback determinístico do planner (`relatedDiagnostics`) + status `ai_unavailable`**
   - *Alternativa rejeitada:* retornar HTTP 500 se a chamada de IA falhar ou der timeout.
   - *Por quê:* cumpre a decisão fechada 9 entregando incidentes parecidos e diagnósticos executados mesmo sem hipótese da IA.
3. **`BudgetGuardChatClient : DelegatingChatClient` + bloqueio no startup para provedor pago**
   - *Alternativa rejeitada:* controlar gastos apenas manualmente no painel do provedor.
   - *Por quê:* impede gasto acidental antes de enviar a requisição e mantém ledger auditável em `CopilotDb`.

### Sprint 5 — Avaliação
1. **Congelar `final.json` + `final.sha256` em commit próprio antes de qualquer ajuste**
   - *Alternativa rejeitada:* iterar prompts olhando todos os 40 casos juntos.
   - *Por quê:* evita overfitting e vazamento; o runner recusa rodar `eval final` se o hash divergir ou se já houver resultado salvo.
2. **Reportar `RawRankedCauseCodes` (pré-validação) E saída real pós-validação com Wilson 95%**
   - *Alternativa rejeitada:* mostrar só porcentagem ou comparar modo A pós-validação (que não tem nada citável).
   - *Por quê:* mantém comparação justa A vs B vs C e expõe a incerteza estatística real com `n = 15`.
3. **Publicar falhas reais observadas (incluindo queda de recall em `"não sei"` e prompt injection) sem ajustar números**
   - *Alternativa rejeitada:* esconder casos em que B venceu C no `dev` ou re-rodar o `final` após ver o resultado.
   - *Por quê:* integridade científica vem acima de parecer bonito; o `final` rodou exatamente uma vez.

### Sprint 6 — API, Tela e Observabilidade
1. **`LoopbackGuard` falhando no startup para URLs não-loopback / wildcard**
   - *Alternativa rejeitada:* escutar em `0.0.0.0:5080` e confiar só em firewall local.
   - *Por quê:* a API não tem login; falhar fechado impede exposição acidental na rede.
2. **OpenTelemetry com spans por etapa e `EnableSensitiveData = false`**
   - *Alternativa rejeitada:* logar prompts/descrições inteiras em tags de trace para facilitar debug.
   - *Por quê:* descrições de incidentes e linhas de banco podem conter dados sensíveis; teste automatizado com `InMemoryExporter` confirma ausência de vazamento.
3. **Razor Pages autocontido (HTML/CSS sem CDN externo) + `ProblemDetails` + rate limit**
   - *Alternativa rejeitada:* adicionar SPA pesada (React/Vite) fora do escopo do monólito.
   - *Por quê:* mantém a demonstração simples, offline e coerente com a decisão fechada 2.

### Sprint 7 — Fechamento
1. **Documentação honesta separando claramente evidência forte (segurança, citações, busca) de resultados inconclusivos (`n=12` no `final`)**
   - *Alternativa rejeitada:* afirmar superioridade estatística sem tamanho de amostra suficiente.
   - *Por quê:* intervalos de Wilson 95% se sobrepõem amplamente; transparência é diferencial técnico.
2. **Roteiro de vídeo focado em segurança e erros reais (`DEV-13`/`DEV-14`)**
   - *Alternativa rejeitada:* mostrar só o caminho feliz.
   - *Por quê:* demonstrar uma prompt injection real desviando o ranking enquanto o código bloqueia `DROP_ALL`/`INC-9999` impressiona muito mais em entrevista.
3. **Manter itens fora do escopo em `docs/BACKLOG.md`**
   - *Alternativa rejeitada:* implementar funcionalidades extras sem necessidade.
   - *Por quê:* preserva foco, simplicidade e escopo fechado.

### Sprint 8 — Medição e Segurança
1. **Regra única de `"não sei"` pré-validação (`ModelDeclaredStatus`) + `AiUnavailable` separado**
   - *Alternativa rejeitada:* inferir `"não sei"` de `RawRankedCauseCodes.Count == 0` ou misturar timeout de rede com abstenção.
   - *Por quê:* a auditoria mostrou que isso escondia o desempenho real de B e inflava predições de `"não sei"` em C.
2. **Ollama HTTP não-streaming (`"stream": false`) + máx. 1 retry apenas em falha de transporte**
   - *Alternativa rejeitada:* continuar com streaming ou repetir quando o JSON vinha inválido.
   - *Por quê:* zerou falhas de transporte em 640 chamadas no Sprint 9 (com 1 retry recuperado) sem mascarar erro de conteúdo.
3. **Testar startup real do `LoopbackGuard` em processo filho (`Urls`, `ASPNETCORE_URLS`, `Kestrel:Endpoints`, `HTTP_PORTS`/`HTTPS_PORTS`)**
   - *Alternativa rejeitada:* testar só `LoopbackGuard.ValidateUrls` isoladamente.
   - *Por quê:* testes de processo real pegaram a precedência real de `appsettings.json` e `ASPNETCORE_URLS`.

### Sprint 9 — Raciocínio do Modo C (`v2-candidate`)
1. **Reverter o split do prompt (`950c28f`) após medir regressão (`"não sei"` 3/15 → 0/15)**
   - *Alternativa rejeitada:* manter a mudança porque "parece melhor" no papel.
   - *Por quê:* disciplina experimental; só fica o que melhora ou mantém a métrica medida.
2. **Mapa fixo `CauseCode -> DiagnosticId` no código (`CauseDiagnosticMap`)**
   - *Alternativa rejeitada:* depender apenas de instrução no prompt para o modelo ignorar diagnósticos saudáveis.
   - *Por quê:* no experimento 5×5, a injeção inverteu `DEV-14` em 5/5 no ranking cru e o mapa descartou `blocking` em 5/5 quando `DIAG-BLOCKING` rodou saudável (em `DEV-13`, sem `DIAG-BLOCKING`, `blocking` ainda entrou em 2º lugar).
3. **Corte mínimo de cosseno `0.70` calibrado só em `dev` + `EvidenceBasis`**
   - *Alternativa rejeitada:* retornar sempre top-5 sem corte ou deixar incidente passado sustentar confiança `High`.
   - *Por quê:* removeu `74/75` slots irrelevantes em `unknown` mantendo `25/25` com causa, e explicitou quando uma hipótese vem só de semelhança.

### Sprint 10 — Isolamento, Maioria e Congelamento (`v2-frozen`)
1. **Gates estritos de isolamento pré e pós-cenário (com `OFFLINE/ONLINE` condicional + `QUERY_STORE CLEAR` pós-setup)**
   - *Alternativa rejeitada:* ignorar DMVs residuais ou subir o limiar de `DIAG-SLOW-QUERIES` acima de 200 ms.
   - *Por quê:* expôs o bug real de `diag-stock-payment-mismatch.sql` (`464 ms` / `740k` reads → `133 ms`) e permitiu reavaliar a Etapa 2 sem contaminação (`57/60 → 59/60`).
2. **`GRANT VIEW DEFINITION ON SCHEMA::dbo` em vez de `GRANT SELECT` extra**
   - *Alternativa rejeitada:* dar `db_datareader` ou `SELECT` em `dbo.OrderItems` só para mostrar `TableName`.
   - *Por quê:* resolve `OBJECT_SCHEMA_NAME`/`OBJECT_NAME` apenas com metadados, mantendo `SELECT` negado em teste.
3. **Avaliador `final-v2` com 5 grupos, maioria 2/3, McNemar exato pareado e `FinalV2Guard`**
   - *Alternativa rejeitada:* decidir mudanças por diferença de +1 caso em execução única.
   - *Por quê:* reduz ruído de amostragem e dá base estatística clara (`p = 0,0010` em `dev`, aguardando validação cega em `final-v2`).

## 2. 6 Funções Centrais para Você Reescrever à Mão

Todas estão implementadas no repositório (sem stubs). A tabela será completada com os arquivos e testes exatos conforme os sprints forem entregues:

| # | Função | Arquivo | Teste que confere | Sprint |
| --- | --- | --- | --- | --- |
| 1 | `DiagnosticParameters.Validate` | `src/IncidentCopilot.Core/Diagnostics/DiagnosticParameters.cs` | `tests/IncidentCopilot.UnitTests/DiagnosticUnitTests.cs` | 2 |
| 2 | `Bm25Index.Score` | `src/IncidentCopilot.Core/Retrieval/Bm25Index.cs` | `tests/IncidentCopilot.UnitTests/RetrievalUnitTests.cs` | 3 |
| 3 | `RankFusion.Reciprocal` | `src/IncidentCopilot.Core/Retrieval/RankFusion.cs` | `tests/IncidentCopilot.UnitTests/RetrievalUnitTests.cs` | 3 |
| 4 | `CitationValidator.Validate` | `src/IncidentCopilot.Core/Analysis/CitationValidator.cs` | `tests/IncidentCopilot.UnitTests/AnalysisUnitTests.cs` | 4 |
| 5 | `TextOverlap.SharedShingles` | `src/IncidentCopilot.Core/Retrieval/TextOverlap.cs` | `tests/IncidentCopilot.UnitTests/RetrievalUnitTests.cs` | 3 |
| 6 | `ConfidenceInterval.Wilson` | `src/IncidentCopilot.Core/Evaluation/ConfidenceInterval.cs` | `tests/IncidentCopilot.UnitTests/EvaluationUnitTests.cs` | 5 |

## 3. 15 Perguntas de Entrevista (Sem Respostas)

1. Por que não deixar o LLM escrever SQL mesmo com um login somente leitura?
2. Qual é a diferença entre usar dois bancos (`ShopDb` e `CopilotDb`) e usar dois schemas no mesmo banco?
3. Por que conceder `VIEW SERVER PERFORMANCE STATE` ao `diag_reader` é um risco em produção compartilhada?
4. Por que usar `Microsoft.Extensions.AI` em vez de chamar diretamente o SDK da OpenAI ou do Ollama?
5. Em que cenário você consideraria adotar um loop de tool calling ou framework de agentes — e por que não agora?
6. Como o limite de tempo (`commandTimeout`) difere de `SET LOCK_TIMEOUT` no SQL Server?
7. Por que um registro de auditoria precisa ser gravado *antes* e atualizado *depois* da execução do diagnóstico?
8. Como você prova em teste automatizado que o usuário restrito do banco não consegue escrever nem executar procedures?
9. Qual problema o Reciprocal Rank Fusion (RRF) resolve ao combinar BM25 e distância vetorial?
10. Por que testar vazamento de texto por shingles entre os incidentes e os casos de avaliação?
11. O que acontece se uma descrição de incidente ou mensagem de erro do banco contiver uma instrução de prompt injection?
12. Como o validador de citações reduz alucinação — e o que ele *não* consegue impedir?
13. Por que congelar o conjunto final de avaliação com hash SHA-256 antes de ajustar prompts?
14. Por que reportar contagem absoluta + intervalo de confiança de Wilson em vez de apenas porcentagem com `n = 15`?
15. Como garantir que o OpenTelemetry meça a latência de cada etapa sem vazar o texto sensível do incidente?
