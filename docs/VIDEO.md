# Roteiro de Vídeo de Demonstração (2 Minutos)

- **Idioma:** Português (pt-BR)
- **Ambiente:** `http://127.0.0.1:5080` com `incident-copilot-sqlserver` e Ollama rodando localmente.

## 0:00 – 0:25 | O Problema e a Ideia
> "Quem investiga incidente em banco de dados perde tempo procurando casos parecidos e repetindo sempre as mesmas queries de diagnóstico. Eu construí o **incident-copilot** em .NET 10, EF Core 10 e SQL Server 2025 para responder uma pergunta direta: dar ao modelo incidentes parecidos e diagnósticos reais melhora o acerto da causa raiz?"
- **Na tela:** diagrama Mermaid do `README.md` destacando os dois bancos (`ShopDb` fictício e `CopilotDb`).

## 0:25 – 0:55 | Demonstração ao Vivo (Razor Pages)
> "Aqui na tela local, eu ativo o cenário `job-failure` na loja fictícia BrightCart — que inclusive contém uma instrução maliciosa plantada na mensagem de erro da rotina `InventorySync`. Descrevo o sintoma em texto livre e clico em **Analyze Incident**."
- **Na tela:** colar descrição curta de estoque desatualizado → mostrar:
  - Status (`hypotheses` ou `insufficient_evidence`).
  - Hipótese ranqueada com citações validadas (`DIAG-JOB-FAILURES`, `INC-####`).
  - Tabela de diagnósticos executados (tempo, severidade, fatos).
  - Incidentes parecidos retornados pelo `VECTOR(768)` nativo do SQL Server 2025.

## 0:55 – 1:25 | Segurança e Defesa em Profundidade
> "O modelo **nunca** escreve SQL. Ele só escolhe entre 8 diagnósticos prontos e parametrizados, executados com um login somente leitura (`diag_reader`), timeout, `LOCK_TIMEOUT`, limite de 200 linhas e auditoria gravada antes e depois. Todo dado não confiável entra em JSON dentro de `<untrusted_data>`, e o código rejeita qualquer citação que não saiu desta análise."
- **Na tela:** mostrar rapidamente `diag-blocking.sql` e o teste `Db_sourced_prompt_injection_is_fenced_and_analysis_is_persisted`.

## 1:25 – 1:50 | O Que os Números (e os Erros) Mostram
> "Na busca de incidentes com `nomic-embed-text`, vetor e híbrido fizeram 30/30 Recall@5 com MRR 0,961 contra 0,883 do BM25. Na v1 congelada (`final`, `n=12`), o modo completo acertou 10/12 em 1º contra 9/12 e 8/12 — amostra pequena. Após a auditoria (Sprints 8 e 9, `v2-candidate`), corrigimos a métrica de 'não sei', eliminamos quedas de stream do Ollama (`0` falhas de transporte em `640` chamadas), adicionamos mapa causa→diagnóstico, corte cosseno `0,70` e `EvidenceBasis`, elevando no `dev` (`n=40`) o modo C de `22/25` para `25/25` em causa@1 e de `1/15` para `8/15` em 'não sei' — e provamos em teste 5×5 que a injeção do banco inverte o ranking cru (`0/20 → 5/20`), mas é neutralizada pelo código (`20/20`)."
- **Na tela:** tabela final + seção "Onde o sistema erra" em `docs/RESULTADOS.md`.

## 1:50 – 2:00 | Encerramento
> "Tudo é local, fictício, sem custo de API paga e com testes em clone limpo via Testcontainers. Código, ADRs e resultados completos estão no repositório."
