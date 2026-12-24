-- column wall_version needs_slice_generation
ALTER TABLE wall_version ADD needs_slice_generation TINYINT(1) NOT NULL DEFAULT 0;
-- column cnc_wall design_edit_number
ALTER TABLE cnc_wall ADD design_edit_number BIGINT NOT NULL DEFAULT 0;
