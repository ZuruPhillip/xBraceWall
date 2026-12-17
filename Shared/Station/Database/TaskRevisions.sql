-- Each additive DDL step has an independently checkable postcondition.
-- table production_item_revision
CREATE TABLE production_item_revision (
 id BIGINT PRIMARY KEY AUTO_INCREMENT, production_order_item_id BIGINT NOT NULL, revision_no INT NOT NULL,
 parent_revision_id BIGINT NULL, source_process_task_id BIGINT NOT NULL, station_id BIGINT NOT NULL, operator_id BIGINT NOT NULL,
 reason VARCHAR(1024) NOT NULL, schema_version VARCHAR(64) NOT NULL, content_hash CHAR(64) NOT NULL,
 bim_json MEDIUMTEXT NOT NULL, created_at DATETIME(6) NOT NULL,
 UNIQUE KEY ux_item_revision (production_order_item_id,revision_no),
 FOREIGN KEY (production_order_item_id) REFERENCES production_order_item(id),
 FOREIGN KEY (source_process_task_id) REFERENCES process_task(id), FOREIGN KEY (station_id) REFERENCES station(id),
 FOREIGN KEY (operator_id) REFERENCES workstation_user(id), FOREIGN KEY (parent_revision_id) REFERENCES production_item_revision(id)
);
-- table process_task_dispatch
CREATE TABLE process_task_dispatch (
 id BIGINT PRIMARY KEY AUTO_INCREMENT, request_id VARCHAR(36) NOT NULL UNIQUE, process_task_id BIGINT NOT NULL,
 revision_id BIGINT NULL, start_instruction INT NOT NULL, station_id BIGINT NOT NULL, operator_id BIGINT NOT NULL, status INT NOT NULL,
 requested_at DATETIME(6) NOT NULL, confirmed_at DATETIME(6), verified_by BIGINT, verified_at DATETIME(6), verification VARCHAR(1024),
 KEY ix_dispatch_task_time (process_task_id,requested_at,id),
 FOREIGN KEY (process_task_id) REFERENCES process_task(id), FOREIGN KEY (revision_id) REFERENCES production_item_revision(id),
 FOREIGN KEY (station_id) REFERENCES station(id), FOREIGN KEY (operator_id) REFERENCES workstation_user(id),
 FOREIGN KEY (verified_by) REFERENCES workstation_user(id)
);
-- column production_order_item current_revision_id
ALTER TABLE production_order_item ADD current_revision_id BIGINT NULL, ADD FOREIGN KEY (current_revision_id) REFERENCES production_item_revision(id);
-- column process_task effective_revision_id
ALTER TABLE process_task ADD effective_revision_id BIGINT NULL, ADD FOREIGN KEY (effective_revision_id) REFERENCES production_item_revision(id);
-- column process_task physical_review_required
ALTER TABLE process_task ADD physical_review_required BOOLEAN NOT NULL DEFAULT FALSE;
-- column process_task physical_review_reason
ALTER TABLE process_task ADD physical_review_reason VARCHAR(1024) NULL;
-- column process_task legacy_review_required
ALTER TABLE process_task ADD legacy_review_required BOOLEAN NOT NULL DEFAULT FALSE;
-- column process_task legacy_verification
ALTER TABLE process_task ADD legacy_verification VARCHAR(1024) NULL;
-- column process_task legacy_verified_by
ALTER TABLE process_task ADD legacy_verified_by BIGINT NULL;
-- column process_task legacy_verified_at
ALTER TABLE process_task ADD legacy_verified_at DATETIME(6) NULL;
-- column opc_write_record dispatch_id
ALTER TABLE opc_write_record ADD dispatch_id BIGINT NULL, ADD FOREIGN KEY (dispatch_id) REFERENCES process_task_dispatch(id);
-- column cnc_wall effective_revision_id
ALTER TABLE cnc_wall ADD effective_revision_id BIGINT NULL, ADD FOREIGN KEY (effective_revision_id) REFERENCES production_item_revision(id);
-- column cnc_plc_instruction revision_id
ALTER TABLE cnc_plc_instruction ADD revision_id BIGINT NULL, ADD FOREIGN KEY (revision_id) REFERENCES production_item_revision(id);
-- column cnc_validation_error revision_id
ALTER TABLE cnc_validation_error ADD revision_id BIGINT NULL, ADD FOREIGN KEY (revision_id) REFERENCES production_item_revision(id);
-- column cnc_data_check_record revision_id
ALTER TABLE cnc_data_check_record ADD revision_id BIGINT NULL, ADD FOREIGN KEY (revision_id) REFERENCES production_item_revision(id);
-- column cnc_machining_record revision_id
ALTER TABLE cnc_machining_record ADD revision_id BIGINT NULL, ADD FOREIGN KEY (revision_id) REFERENCES production_item_revision(id);
-- index production_order_item ix_item_page
CREATE INDEX ix_item_page ON production_order_item(production_order_id,sort_order,id);
-- index process_task ix_station_work
CREATE INDEX ix_station_work ON process_task(process_code,status,station_id,production_order_item_id);
-- index production_order ix_order_line_page
CREATE INDEX ix_order_line_page ON production_order(production_line_id,id);
