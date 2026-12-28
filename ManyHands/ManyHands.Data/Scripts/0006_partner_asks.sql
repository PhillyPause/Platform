-- Partners as relationships, and what we ask of them as asks (MANYHANDS.md,
-- "Partner outreach"). Until now a partner had one status that meant both, so
-- it went out of date the moment an event ended.
--
-- Adds columns, fills the new ones in from the old status, and changes
-- nothing that was there: outreach_status and its dates stay on the row,
-- unread.
--
-- An organization is a partner once stage is set (PartnerStage). An
-- engagement is an ask once ask_rung is set (AskRung); lobbying and venue
-- engagements leave it null. An ask's activity_id is the event it is for,
-- null when it hangs on none.

ALTER TABLE crm_organizations
    ADD COLUMN owner_id uuid REFERENCES volunteers (id),
    ADD COLUMN stage integer
        CONSTRAINT crm_organizations_stage_check CHECK (stage BETWEEN 0 AND 4);

ALTER TABLE crm_engagements
    ADD COLUMN ask_rung integer
        CONSTRAINT crm_engagements_ask_rung_check CHECK (ask_rung BETWEEN 0 AND 4),
    ADD COLUMN activity_id uuid REFERENCES activities (id) ON DELETE SET NULL,
    ADD COLUMN asked_at timestamp with time zone,
    ADD COLUMN followed_up_at timestamp with time zone,
    ADD COLUMN replied_at timestamp with time zone;

CREATE INDEX ix_crm_organizations_stage
    ON crm_organizations (stage) WHERE stage IS NOT NULL AND NOT is_deleted;
CREATE INDEX ix_crm_engagements_asks
    ON crm_engagements (activity_id, status) WHERE ask_rung IS NOT NULL AND NOT is_deleted;

-- 0 not contacted: New. 4 sharing: Helping. 5 co-hosting: Partner.
-- 6 declined: Not now. Contacted, followed up, replied, no reply: In touch.
UPDATE crm_organizations
   SET stage = CASE outreach_status WHEN 0 THEN 0 WHEN 4 THEN 2 WHEN 5 THEN 3 WHEN 6 THEN 4 ELSE 1 END
 WHERE outreach_status IS NOT NULL;

-- Whoever has been contacted was asked something: the rung on their row, or
-- else to share our link (to co-host, for a co-host). A date nobody recorded
-- becomes their last touch, or failing that today, so nobody is followed up
-- a second time for want of one.
INSERT INTO crm_engagements
    (organization_id, title, status, ask_rung, asked_at, followed_up_at, replied_at)
SELECT o.id,
       CASE COALESCE(o.ask_rung, CASE WHEN o.outreach_status = 5 THEN 3 ELSE 0 END)
           WHEN 0 THEN 'Share our link'
           WHEN 1 THEN 'Table at their event'
           WHEN 2 THEN 'A speaker slot'
           WHEN 3 THEN 'Co-host an event'
           ELSE 'A shared action'
       END,
       -- EngagementStatus: 1 asked, 2 talking, 3 said yes, 6 said no, 7 no reply.
       CASE o.outreach_status WHEN 1 THEN 1 WHEN 2 THEN 1 WHEN 3 THEN 2 WHEN 4 THEN 3 WHEN 5 THEN 3 WHEN 6 THEN 6 ELSE 7 END,
       COALESCE(o.ask_rung, CASE WHEN o.outreach_status = 5 THEN 3 ELSE 0 END),
       COALESCE(o.first_contacted_at, touched.at, now()),
       CASE WHEN o.outreach_status IN (2, 7) THEN COALESCE(o.followed_up_at, touched.at, now()) ELSE o.followed_up_at END,
       CASE WHEN o.outreach_status IN (3, 4, 5, 6) THEN COALESCE(o.replied_at, touched.at, now()) ELSE o.replied_at END
  FROM crm_organizations o
  LEFT JOIN LATERAL (
      SELECT max(i.occurred_at) AS at FROM crm_interactions i WHERE i.organization_id = o.id
  ) touched ON true
 WHERE o.outreach_status > 0 AND NOT o.is_deleted;
